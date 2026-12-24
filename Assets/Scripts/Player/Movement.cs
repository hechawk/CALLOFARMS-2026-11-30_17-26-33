using System.Collections.Generic;
using Unity.Netcode.Components;
using UnityEngine;

public class Movement : MonoBehaviour
{
    [SerializeField] float movementSpeed = 5f;
    [SerializeField] float reconcileThreshold = 0.05f;
    [SerializeField] float sprintModifier = 2f;
    [SerializeField] float jumpHeight = 1.2f;

    [Header("Acceleration")]
    [SerializeField] float groundAcceleration = 60f;
    [SerializeField] float groundDeceleration = 50f;
    [SerializeField] float airAcceleration = 20f;
    [SerializeField] float fallGravityMultiplier = 1.7f;

    [Header("Crouch (hold)")]
    [SerializeField] Transform eye;                 // lowered while crouching
    [SerializeField] float crouchSpeed = 2.5f;
    [SerializeField] float crouchHeight = 1.5f;
    [SerializeField] float crouchEyeDrop = 0.3f;

    PlayerNetwork net;
    Health health;
    CharacterController cc;
    NetworkTransform netTransform;
    InputSystem_Actions controls;

    float verticalVelocity;
    Vector3 horizontalVelocity;
    bool jumpQueued;

    // Read by the camera effects
    public Vector3 HorizontalVelocity => horizontalVelocity;
    public float VerticalVelocity => verticalVelocity;
    public bool Grounded { get; private set; }
    public bool Crouched { get; private set; }

    // Underground. The server decides; the owner hears about it with their position.
    public bool Burrowed { get; private set; }
    [SerializeField] float burrowSpeed = 8f;
    float slowed = 1f;   // e.g. while blocking. Below 1 they can't sprint either.

    // Being pulled along a rope. The server decides; the owner hears about it with their position.
    [SerializeField] float pullAcceleration = 110f;
    bool pulled;
    Vector3 pullPoint;
    float pullSpeed;
    Object puller;      // server only: what is pulling

    float standHeight, standCenterY, standEyeY;

    struct Pending { public InputPayload input; public Vector3 predictedPos; }
    readonly List<Pending> pending = new();

    void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        health = GetComponent<Health>();
        cc = GetComponent<CharacterController>();
        netTransform = GetComponent<NetworkTransform>();
        controls = new InputSystem_Actions();
        standHeight = cc.height;
        standCenterY = cc.center.y;
        standEyeY = eye.localPosition.y;

        net.Spawned += OnSpawned;
        net.Despawned += OnDespawned;
        net.CollectInput += OnCollectInput;
        net.OwnerInputReady += OnOwnerInput;
        net.ServerInputProcessed += OnServerInput;
        net.OwnerStateReceived += OnOwnerState;
        if (health != null) health.Changed += OnHealthChanged;
    }

    void Update()
    {
        if (net.IsOwner && !PauseMenu.IsOpen && controls.Player.Jump.IsPressed()) jumpQueued = true;

        // Runs on the server too, because shots start from the eye
        var p = eye.localPosition;
        p.y = Mathf.MoveTowards(p.y, Crouched ? standEyeY - crouchEyeDrop : standEyeY, 2.5f * Time.deltaTime);
        eye.localPosition = p;
    }

    void OnDestroy()
    {
        net.Spawned -= OnSpawned;
        net.Despawned -= OnDespawned;
        net.CollectInput -= OnCollectInput;
        net.OwnerInputReady -= OnOwnerInput;
        net.ServerInputProcessed -= OnServerInput;
        net.OwnerStateReceived -= OnOwnerState;
        if (health != null) health.Changed -= OnHealthChanged;

        controls.Player.Disable();
        controls.Dispose();
    }

    void OnSpawned()
    {
        cc.enabled = CanCollide;
        if (net.IsOwner) controls.Player.Enable();
        if (net.IsOwner && !net.IsServer) netTransform.enabled = false;
    }

    bool IsDead => health != null && health.IsDead;

    // Off while dead, so an invisible body can't block shots or other players
    bool CanCollide => (net.IsServer || net.IsOwner) && !IsDead;

    void OnHealthChanged(int previous, int current)
    {
        cc.enabled = CanCollide;
        if (!IsDead) return;

        verticalVelocity = 0f;
        horizontalVelocity = Vector3.zero;
        dashTimeLeft = 0f;
        pulled = false;
        puller = null;
        SetCrouched(false);
    }

    void SetCrouched(bool crouch)
    {
        if (Crouched == crouch) return;
        Crouched = crouch;

        // Shrink from the top, so the feet stay where they are
        float height = crouch ? crouchHeight : standHeight;
        cc.height = height;
        cc.center = new Vector3(cc.center.x, standCenterY - (standHeight - height) * 0.5f, cc.center.z);
    }

    // Is there space above to stand up? A cast ignores whatever it starts inside, including ourselves.
    bool HasHeadroom()
    {
        float scale = transform.lossyScale.y;
        float radius = cc.radius * 0.9f;
        Vector3 top = transform.position + Vector3.up * ((cc.center.y + cc.height * 0.5f - cc.radius) * scale);
        return !Physics.SphereCast(top, radius * scale, Vector3.up, out _, (standHeight - crouchHeight + 0.05f) * scale,
                                   Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
    }

    void OnDespawned() => controls.Player.Disable();

    // Owner: contribute my part of this tick's input.
    void OnCollectInput(ref InputPayload input)
    {
        if (PauseMenu.IsOpen) { jumpQueued = false; return; }   // stand still

        input.move = controls.Player.Move.ReadValue<Vector2>();
        input.buttons = input.buttons
            .Set(Buttons.Sprint, controls.Player.Sprint.IsPressed())
            .Set(Buttons.Crouch, controls.Player.Crouch.IsPressed())
            .Set(Buttons.Jump, jumpQueued);
        jumpQueued = false;
    }

    // Owner client: predict immediately (the host doesn't predict, the server step handles it).
    void OnOwnerInput(InputPayload input)
    {
        if (net.IsServer) return;
        Simulate(input);
        pending.Add(new Pending { input = input, predictedPos = transform.position });
        if (pending.Count > 120) pending.RemoveAt(0);
    }

    // Server: authoritative step, then reply to the owner.
    void OnServerInput(InputPayload input)
    {
        Simulate(input);

        if (!net.IsOwner)
        {
            net.SendState(new StatePayload
            {
                lastProcessedSeq = input.seq,
                position = transform.position,
                verticalVelocity = verticalVelocity,
                horizontalVelocity = horizontalVelocity,
                crouched = Crouched,
                burrowed = Burrowed,
                slowed = slowed,
                pulled = pulled,
                pullPoint = pullPoint,
                pullSpeed = pullSpeed
            });
        }
    }

    // Owner client: reconcile against the server's reply.
    void OnOwnerState(StatePayload state)
    {
        if (net.IsServer) return;

        int idx = pending.FindIndex(p => p.input.seq == state.lastProcessedSeq);
        if (idx < 0) return;

        SetBurrowed(state.burrowed);
        slowed = state.slowed;
        pulled = state.pulled;
        pullPoint = state.pullPoint;
        pullSpeed = state.pullSpeed;

        float error = Vector3.Distance(pending[idx].predictedPos, state.position);
        pending.RemoveRange(0, idx + 1);
        if (error <= reconcileThreshold) return;

        cc.enabled = false;
        transform.position = state.position;
        cc.enabled = CanCollide;
        verticalVelocity = state.verticalVelocity;
        horizontalVelocity = state.horizontalVelocity;
        SetCrouched(state.crouched);

        for (int i = 0; i < pending.Count; i++)
        {
            Simulate(pending[i].input);
            var p = pending[i];
            p.predictedPos = transform.position;
            pending[i] = p;
        }
    }

    // Teleport: server sets the position; the owner gets corrected by reconciliation.
    public void ServerTeleport(Vector3 position)
    {
        if (!net.IsServer) return;

        cc.enabled = false;                      // a CharacterController overrides direct writes otherwise
        transform.position = position;
        cc.enabled = CanCollide;
        verticalVelocity = 0f;
        horizontalVelocity = Vector3.zero;

        // Stops remote players seeing you slide across the gap. (If your NGO version lacks this, drop the line.)
        netTransform.Teleport(position, transform.rotation, transform.localScale);
    }

    // 1 = back to normal
    public void ServerSetSlowed(float multiplier)
    {
        if (net.IsServer) slowed = multiplier;
    }

    public void ServerSetBurrowed(bool burrowed)
    {
        if (net.IsServer) SetBurrowed(burrowed);
    }

    void SetBurrowed(bool burrowed)
    {
        if (Burrowed == burrowed) return;
        Burrowed = burrowed;

        // Shots and other players pass over someone underground
        cc.detectCollisions = !burrowed;
        cc.excludeLayers = burrowed ? 1 << gameObject.layer : 0;
    }

    // Pulls the player straight towards a point, instead of walking and falling. Call it again to move the point.
    // False if something else is already pulling them.
    public bool ServerPull(Object by, Vector3 point, float speed)
    {
        if (!net.IsServer || IsDead || (puller != null && puller != by)) return false;
        puller = by;
        pulled = true;
        pullPoint = point;
        pullSpeed = speed;
        return true;
    }

    // They keep their speed
    public void ServerStopPull(Object by)
    {
        if (!net.IsServer || puller != by) return;
        puller = null;
        pulled = false;
    }

    void SimulatePull()
    {
        float dt = Time.fixedDeltaTime;
        Vector3 to = pullPoint - transform.position;
        Vector3 target = Vector3.ClampMagnitude(to / dt, pullSpeed);
        Vector3 velocity = Vector3.MoveTowards(horizontalVelocity + Vector3.up * verticalVelocity, target, pullAcceleration * dt);
        horizontalVelocity = new Vector3(velocity.x, 0f, velocity.z);
        verticalVelocity = velocity.y;
        cc.Move(velocity * dt);
        Grounded = cc.isGrounded;
    }

    // Throws the player: up and away from an explosion, for example. They can steer against it in the air.
    public void ServerLaunch(Vector3 velocity)
    {
        if (!net.IsServer || IsDead) return;
        dashTimeLeft = 0f;
        verticalVelocity = velocity.y;
        horizontalVelocity = new Vector3(velocity.x, 0f, velocity.z);
    }

    // Dash: server-only extra velocity for a short time.
    Vector3 dashVelocity;
    float dashTimeLeft;

    public void ServerStartDash(Vector3 velocity, float duration)
    {
        if (!net.IsServer) return;
        dashVelocity = velocity;
        dashTimeLeft = duration;
    }

    void Simulate(in InputPayload input)
    {
        transform.rotation = Quaternion.Euler(0f, input.yaw, 0f);

        if (IsDead) return;   // the controller is off, so there is nothing to move

        if (input.buttons.Has(Buttons.Crouch) && !Burrowed) SetCrouched(true);
        else if (Crouched && HasHeadroom()) SetCrouched(false);

        if (pulled) { SimulatePull(); return; }

        float speed = Burrowed ? burrowSpeed : Crouched ? crouchSpeed
            : slowed < 1f ? movementSpeed * slowed
            : input.buttons.Has(Buttons.Sprint) ? movementSpeed * sprintModifier : movementSpeed;
        Vector2 move = Vector2.ClampMagnitude(input.move, 1f);
        Vector3 dir = transform.right * move.x + transform.forward * move.y;

        bool grounded = cc.isGrounded;
        Grounded = grounded;

        if (grounded)
        {
            if (verticalVelocity < 0f) verticalVelocity = -2f;
            if (input.buttons.Has(Buttons.Jump) && !Burrowed)
                verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * Physics.gravity.y);
        }


        float gravity = Physics.gravity.y * (verticalVelocity < 0f ? fallGravityMultiplier : 1f);
        verticalVelocity += gravity * Time.fixedDeltaTime;

        // Ease toward the target speed instead of snapping to it
        Vector3 targetVel = dir * speed;
        bool hasInput = move.sqrMagnitude > 0.001f;
        float rate = hasInput
            ? (grounded ? groundAcceleration : airAcceleration)
            : (grounded ? groundDeceleration : airAcceleration * 0.5f);
        horizontalVelocity = Vector3.MoveTowards(horizontalVelocity, targetVel, rate * Time.fixedDeltaTime);

        Vector3 extra = Vector3.zero;
        if (dashTimeLeft > 0f)
        {
            extra = dashVelocity;
            dashTimeLeft -= Time.fixedDeltaTime;
        }

        Vector3 velocity = horizontalVelocity + Vector3.up * verticalVelocity + extra;
        var hit = cc.Move(velocity * Time.fixedDeltaTime);

        // Bumped a ceiling: start falling now instead of hovering
        if ((hit & CollisionFlags.Above) != 0 && verticalVelocity > 0f) verticalVelocity = 0f;
    }
}