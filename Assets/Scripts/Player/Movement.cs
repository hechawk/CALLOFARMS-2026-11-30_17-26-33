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
    public Vector3 HorizontalVelocity => Stopped ? Vector3.zero : horizontalVelocity;
    public float VerticalVelocity => verticalVelocity;
    public bool Grounded { get; private set; }
    public bool Crouched { get; private set; }

    // Underground. The server decides; the owner hears about it with their position.
    public bool Burrowed { get; private set; }
    [SerializeField] float burrowSpeed = 8f;

    [Header("As a missile, metres per second")]
    [SerializeField] float missileRise = 40f;
    [SerializeField] float missileFall = 32f;
    [SerializeField] float missileSteer = 18f;

    // The server decides; the owner hears about it with their position
    public MissilePhase Missile { get; private set; }
    public bool MissileStopped { get; private set; }   // hit a ceiling going up, or anything going down

    // Can't use powers, be thrown or be pulled
    public bool Transformed => Burrowed || Missile != MissilePhase.None;

    // Trapped in a bubble that carries them up. They can still be pulled, bubble and all.
    float floating;      // speed, 0 = not trapped
    public bool Trapped => floating > 0f;

    // Standing still until a duel starts: they can only look around. The server decides; the owner hears about it with their position.
    public bool Waiting { get; private set; }

    public bool CanAct => !Transformed && !Trapped && !Waiting;

    // Time is slowed or stopped for them. The server decides; the owner hears about it with their position.
    Tempo tempo;
    float pace = 1f;
    public bool Stopped => net.IsServer ? tempo.Stopped : pace <= 0f;

    float slowed = 1f;   // e.g. while blocking. Below 1 they can't sprint either.

    // Being pulled along a rope. The server decides; the owner hears about it with their position.
    [SerializeField] float pullAcceleration = 110f;
    bool pulled;
    Vector3 pullPoint;
    float pullSpeed;
    Object puller;      // server only: what is pulling

    float standHeight, standCenterY, standEyeY;

    // Their normal body. A disguise can make it smaller for a while.
    public float FullHeight { get; private set; }
    public float FullRadius { get; private set; }
    float fullCenterY;
    bool canCrouch = true;
    float CrouchedHeight => crouchHeight * standHeight / FullHeight;
    public float FeetBelow => FullHeight * 0.5f - fullCenterY + cc.skinWidth;   // at normal size
    public bool Pulled => pulled;

    struct Pending { public InputPayload input; public Vector3 predictedPos; }
    readonly List<Pending> pending = new();

    void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        health = GetComponent<Health>();
        tempo = GetComponent<Tempo>();
        cc = GetComponent<CharacterController>();
        netTransform = GetComponent<NetworkTransform>();
        controls = new InputSystem_Actions();
        standHeight = FullHeight = cc.height;
        standCenterY = fullCenterY = cc.center.y;
        FullRadius = cc.radius;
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
        Missile = MissilePhase.None;
        floating = 0f;
        Waiting = false;
        SetCrouched(false);
    }

    void SetCrouched(bool crouch)
    {
        if (Crouched == crouch) return;
        Crouched = crouch;
        FitBody();
    }

    // Shrinks from the top, so the feet stay where they are
    void FitBody()
    {
        float height = Crouched ? CrouchedHeight : standHeight;
        cc.height = height;
        cc.center = new Vector3(cc.center.x, standCenterY - (standHeight - height) * 0.5f, cc.center.z);
    }

    // The server and the owner both do this
    public void SetShape(float height, float radius, bool canCrouch)
    {
        this.canCrouch = canCrouch;
        if (!canCrouch) Crouched = false;
        standHeight = height;
        standCenterY = fullCenterY - (FullHeight - height) * 0.5f;
        cc.radius = radius;
        FitBody();
    }

    // After getting bigger: crouch under something low, and never stay inside a wall
    public void ServerMakeRoom(Vector3 fallback)
    {
        if (!net.IsServer || IsDead || Transformed || Fits(standHeight)) return;
        if (Fits(CrouchedHeight)) SetCrouched(true);
        else ServerMoveToFreeSpot(fallback);
    }

    bool Fits(float height)
    {
        float scale = transform.lossyScale.y, radius = cc.radius * scale;
        Vector3 bottom = transform.position + Vector3.down * (FeetOffset - (cc.skinWidth * scale + radius));
        Vector3 top = bottom + Vector3.up * (height * scale - 2f * radius);
        return !Physics.CheckCapsule(bottom, top, radius * 0.95f, Scenery, QueryTriggerInteraction.Ignore);
    }

    // Right here if there's room to stand, otherwise the nearest place that has it
    public void ServerMoveToFreeSpot(Vector3 fallback)
    {
        const float MaxDistance = 8f;
        Vector3 here = transform.position;
        if (CanStandAt(here, out Vector3 spot))
        {
            if (Vector3.Distance(here, spot) > 0.02f) ServerTeleport(spot);
            return;
        }

        for (float distance = 0.25f; distance <= MaxDistance; distance += 0.25f)
            for (int angle = 0; angle < 360; angle += 15)
                if (CanStandAt(here + Quaternion.Euler(0f, angle, 0f) * Vector3.forward * distance, out spot))
                {
                    ServerTeleport(spot);
                    return;
                }

        ServerTeleport(fallback);
    }

    // Is there space above to stand up? A cast ignores whatever it starts inside, including ourselves.
    bool HasHeadroom()
    {
        float scale = transform.lossyScale.y;
        float radius = cc.radius * 0.9f;
        Vector3 top = transform.position + Vector3.up * ((cc.center.y + cc.height * 0.5f - cc.radius) * scale);
        return !Physics.SphereCast(top, radius * scale, Vector3.up, out _, (standHeight - CrouchedHeight + 0.05f) * scale,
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
        pace = tempo.Pace;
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
                pace = pace,
                missile = Missile,
                floating = floating,
                waiting = Waiting,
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
        pace = state.pace;
        Missile = state.missile;
        floating = state.floating;
        Waiting = state.waiting;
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

    public void ServerSetMissile(MissilePhase phase)
    {
        if (!net.IsServer) return;
        Missile = phase;
        MissileStopped = false;
    }

    public void ServerSetWaiting(bool waiting)
    {
        if (!net.IsServer) return;
        Waiting = waiting;
        if (!waiting) return;
        dashTimeLeft = 0f;
        pulled = false;
        puller = null;
    }

    // 0 = let go
    public void ServerSetFloating(float speed)
    {
        if (!net.IsServer) return;
        floating = speed;
        dashTimeLeft = 0f;
    }

    void SimulateFloating()
    {
        float dt = Time.fixedDeltaTime;
        verticalVelocity = Mathf.MoveTowards(verticalVelocity, floating, 25f * dt);
        horizontalVelocity = Vector3.MoveTowards(horizontalVelocity, Vector3.zero, 15f * dt);
        cc.Move((horizontalVelocity + Vector3.up * verticalVelocity) * dt);
        Grounded = false;
    }

    void SimulateMissile(in InputPayload input)
    {
        float dt = Time.fixedDeltaTime;
        bool rising = Missile == MissilePhase.Rising;
        Vector2 move = rising ? Vector2.zero : Vector2.ClampMagnitude(input.move, 1f);
        Vector3 steer = (transform.right * move.x + transform.forward * move.y) * missileSteer;

        verticalVelocity = Mathf.MoveTowards(verticalVelocity, rising ? missileRise : -missileFall, 140f * dt);
        horizontalVelocity = Vector3.MoveTowards(horizontalVelocity, steer, 80f * dt);
        CollisionFlags hit = cc.Move((horizontalVelocity + Vector3.up * verticalVelocity) * dt);
        MissileStopped = (hit & (rising ? CollisionFlags.Above : CollisionFlags.Below)) != 0;
        Grounded = false;
    }

    // From the parts they wear. The server and the owner both do this.
    float speedBoost = 1f, jumpBoost = 1f;
    public void SetPassive(float speed, float jump)
    {
        speedBoost = speed;
        jumpBoost = jump;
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

        // Shots and other players pass over someone underground, and they pass under walls. SimulateBurrow follows the ground.
        cc.detectCollisions = !burrowed;
        cc.excludeLayers = burrowed ? ~0 : 0;
        dashTimeLeft = 0f;
    }

    // ---------------- Underground ----------------

    const float LedgeHeight = 0.04f;   // any bigger jump in height is a ledge
    static readonly float[] slideAngles = { 0f, 30f, -30f, 60f, -60f, 80f, -80f };
    static readonly RaycastHit[] above = new RaycastHit[32], below = new RaycastHit[32];

    int Scenery => ~((1 << gameObject.layer) | (1 << 2));
    float FeetOffset => ((cc.height * 0.5f - cc.center.y) + cc.skinWidth) * transform.lossyScale.y;

    // Glide along the ground: under anything standing on it, up and down slopes, but not over a ledge
    void SimulateBurrow(in InputPayload input)
    {
        verticalVelocity = 0f;
        Vector3 feet = transform.position + Vector3.down * FeetOffset;
        Grounded = GroundUnder(feet, out RaycastHit ground);
        if (!Grounded) { horizontalVelocity = Vector3.zero; return; }

        Vector2 move = Vector2.ClampMagnitude(input.move, 1f);
        Vector3 target = (transform.right * move.x + transform.forward * move.y) * burrowSpeed;
        float rate = move.sqrMagnitude > 0.001f ? groundAcceleration : groundDeceleration;
        horizontalVelocity = Vector3.MoveTowards(horizontalVelocity, target, rate * Time.fixedDeltaTime);

        // Straight on if possible, otherwise slide along the edge
        Vector3 next = ground.point, velocity = Vector3.zero;
        if (horizontalVelocity.sqrMagnitude > 0.0001f)
            foreach (float angle in slideAngles)
            {
                Vector3 tryVelocity = Quaternion.Euler(0f, angle, 0f) * horizontalVelocity * Mathf.Cos(angle * Mathf.Deg2Rad);
                if (!CanGlide(ground, tryVelocity * Time.fixedDeltaTime, out Vector3 point)) continue;
                next = point;
                velocity = tryVelocity;
                break;
            }

        horizontalVelocity = velocity;
        cc.Move(next + Vector3.up * FeetOffset - transform.position);
    }

    public bool IsOverGround => GroundUnder(transform.position + Vector3.down * FeetOffset, out _);

    bool GroundUnder(Vector3 feet, out RaycastHit ground)
    {
        float scale = transform.lossyScale.y;
        return Physics.Raycast(feet + Vector3.up * (0.1f * scale), Vector3.down, out ground, 0.6f * scale, Scenery, QueryTriggerInteraction.Ignore);
    }

    // A ray that starts inside something ignores it, so this finds the floor beneath walls and boxes
    bool CanGlide(in RaycastHit from, Vector3 step, out Vector3 point)
    {
        float steepest = step.magnitude * Mathf.Tan(cc.slopeLimit * Mathf.Deg2Rad) + LedgeHeight;
        Vector3 to = from.point + step;
        // First high enough for a slope going up, then lower to look beneath a small step
        return Lands(from, to, steepest, steepest, step.magnitude, out point) || Lands(from, to, LedgeHeight, steepest, step.magnitude, out point);
    }

    bool Lands(in RaycastHit from, Vector3 to, float up, float down, float distance, out Vector3 point)
    {
        point = default;
        if (!Physics.Raycast(to + Vector3.up * up, Vector3.down, out RaycastHit hit, up + down, Scenery, QueryTriggerInteraction.Ignore)) return false;
        point = hit.point;

        // The height may only change as much as the slope explains
        float slope = Mathf.Max(Vector3.Angle(from.normal, Vector3.up), Vector3.Angle(hit.normal, Vector3.up));
        if (slope > cc.slopeLimit + 0.5f) return false;
        return Mathf.Abs(hit.point.y - from.point.y) <= distance * Mathf.Tan(slope * Mathf.Deg2Rad) + LedgeHeight;
    }

    // Is there a floor and enough room to stand here, at about the height we're at now?
    public bool CanStandAt(Vector3 spot, out Vector3 position)
    {
        position = default;
        if (!GroundUnder(spot + Vector3.down * FeetOffset, out RaycastHit ground)) return false;
        float slope = Vector3.Angle(ground.normal, Vector3.up);
        if (slope > cc.slopeLimit) return false;

        // On a slope a round bottom doesn't reach the ground in the middle
        float scale = transform.lossyScale.y, radius = cc.radius * scale;
        Vector3 feet = ground.point + Vector3.up * (cc.skinWidth * scale + radius * (1f / Mathf.Cos(slope * Mathf.Deg2Rad) - 1f));
        position = ground.point + Vector3.up * (feet.y - ground.point.y - cc.skinWidth * scale + FeetOffset);

        Vector3 top = feet + Vector3.up * (standHeight * scale - radius);
        return !Physics.CheckCapsule(feet + Vector3.up * radius, top, radius, Scenery, QueryTriggerInteraction.Ignore) && !IsInsideSomething(feet);
    }

    // Something solid just appeared: step out of it, or up on top if there's no room beside it
    public void ServerMoveOutOf(Collider[] solids)
    {
        if (!net.IsServer || IsDead || Burrowed) return;

        Vector3 position = transform.position;
        bool stuck = false, moved = true;
        float skin = cc.skinWidth * transform.lossyScale.y + 0.02f;   // Unity measures the controller without it
        for (int i = 0; i < 8 && moved; i++)
        {
            moved = false;
            foreach (Collider solid in solids)
            {
                if (!Physics.ComputePenetration(cc, position, transform.rotation, solid, solid.transform.position, solid.transform.rotation, out Vector3 way, out float distance)) continue;
                position += way * (distance + skin);
                stuck = moved = true;
            }
        }
        if (!stuck) return;

        float scale = transform.lossyScale.y, radius = cc.radius * scale * 0.95f;
        Vector3 middle = position + cc.center * scale, half = Vector3.up * (cc.height * 0.5f * scale - radius);
        if (moved || Physics.CheckCapsule(middle - half, middle + half, radius, Scenery, QueryTriggerInteraction.Ignore))
        {
            float top = float.MinValue;
            var down = new Ray(transform.position + Vector3.up * 50f, Vector3.down);
            foreach (Collider solid in solids)
                if (solid.Raycast(down, out RaycastHit hit, 100f)) top = Mathf.Max(top, hit.point.y);
            position = transform.position;
            position.y = Mathf.Max(position.y, top + FeetOffset);
        }
        ServerTeleport(position);
    }

    // Mesh colliders are hollow, so an overlap check misses them from the inside.
    // Inside means there's a top above us, but no underside.
    bool IsInsideSomething(Vector3 point)
    {
        const float Height = 100f;
        int tops = Physics.RaycastNonAlloc(point + Vector3.up * Height, Vector3.down, above, Height, Scenery, QueryTriggerInteraction.Ignore);
        int undersides = Physics.RaycastNonAlloc(point, Vector3.up, below, Height, Scenery, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < tops; i++)
        {
            bool open = false;
            for (int j = 0; j < undersides && !open; j++) open = below[j].collider == above[i].collider;
            if (!open) return true;
        }
        return false;
    }


    // Pulls the player straight towards a point, instead of walking and falling. Call it again to move the point.
    // False if something else is already pulling them.
    public bool ServerPull(Object by, Vector3 point, float speed)
    {
        if (!net.IsServer || IsDead || Transformed || Waiting || (puller != null && puller != by)) return false;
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
        if (!net.IsServer || IsDead || Missile != MissilePhase.None || Trapped || Waiting) return;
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
        if (pace <= 0f && !IsDead) return;   // hangs there with the speed it had

        transform.rotation = Quaternion.Euler(0f, input.yaw, 0f);

        if (IsDead) return;   // the controller is off, so there is nothing to move

        if (Burrowed) { SetCrouched(false); SimulateBurrow(input); return; }

        if (input.buttons.Has(Buttons.Crouch) && CanAct && canCrouch) SetCrouched(true);
        else if (Crouched && HasHeadroom()) SetCrouched(false);

        if (Missile != MissilePhase.None) { SimulateMissile(input); return; }
        if (pulled) { SimulatePull(); return; }
        if (Trapped) { SimulateFloating(); return; }

        float speed = Crouched ? crouchSpeed
            : slowed < 1f ? movementSpeed * slowed
            : input.buttons.Has(Buttons.Sprint) ? movementSpeed * sprintModifier : movementSpeed;
        speed *= pace * speedBoost;
        Vector2 move = Waiting ? Vector2.zero : Vector2.ClampMagnitude(input.move, 1f);
        Vector3 dir = transform.right * move.x + transform.forward * move.y;

        bool grounded = cc.isGrounded;
        Grounded = grounded;

        if (grounded)
        {
            if (verticalVelocity < 0f) verticalVelocity = -2f;
            if (input.buttons.Has(Buttons.Jump) && !Waiting)
                verticalVelocity = Mathf.Sqrt(jumpHeight * jumpBoost * -2f * Physics.gravity.y);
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