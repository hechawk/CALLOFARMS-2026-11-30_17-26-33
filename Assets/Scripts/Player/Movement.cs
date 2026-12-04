using System.Collections.Generic;
using Unity.Netcode.Components;
using UnityEngine;

public class Movement : MonoBehaviour
{
    [SerializeField] float movementSpeed = 5f;
    [SerializeField] float reconcileThreshold = 0.05f;
	[SerializeField] float sprintModifier = 2f;
	[SerializeField] float jumpHeight = 1.2f;

    PlayerNetwork net;
    CharacterController cc;
    NetworkTransform netTransform;
    InputSystem_Actions controls;

    float verticalVelocity;
	bool jumpQueued;
    struct Pending { public InputPayload input; public Vector3 predictedPos; }
    readonly List<Pending> pending = new();

    void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        cc = GetComponent<CharacterController>();
        netTransform = GetComponent<NetworkTransform>();
        controls = new InputSystem_Actions();

        net.Spawned += OnSpawned;
        net.Despawned += OnDespawned;
        net.CollectInput += OnCollectInput;
        net.OwnerInputReady += OnOwnerInput;
        net.ServerInputProcessed += OnServerInput;
        net.OwnerStateReceived += OnOwnerState;
    }

	void Update()
	{
		if (net.IsOwner && controls.Player.Jump.IsPressed()) jumpQueued = true;
	}

    void OnDestroy()
    {
        net.Spawned -= OnSpawned;
        net.Despawned -= OnDespawned;
        net.CollectInput -= OnCollectInput;
        net.OwnerInputReady -= OnOwnerInput;
        net.ServerInputProcessed -= OnServerInput;
        net.OwnerStateReceived -= OnOwnerState;
    }

    void OnSpawned()
    {
        cc.enabled = net.IsServer || net.IsOwner;
        if (net.IsOwner) controls.Player.Enable();
        if (net.IsOwner && !net.IsServer) netTransform.enabled = false;
    }

    void OnDespawned() => controls.Player.Disable();

    // Owner: contribute my part of this tick's input.
    void OnCollectInput(ref InputPayload input){
		input.move = controls.Player.Move.ReadValue<Vector2>();
        input.buttons = input.buttons
            .Set(Buttons.Sprint, controls.Player.Sprint.IsPressed())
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
                verticalVelocity = verticalVelocity
            });
        }
    }

    // Owner client: reconcile against the server's reply.
    void OnOwnerState(StatePayload state)
    {
        if (net.IsServer) return;

        int idx = pending.FindIndex(p => p.input.seq == state.lastProcessedSeq);
        if (idx < 0) return;

        float error = Vector3.Distance(pending[idx].predictedPos, state.position);
        pending.RemoveRange(0, idx + 1);
        if (error <= reconcileThreshold) return;

        cc.enabled = false;
        transform.position = state.position;
        cc.enabled = true;
        verticalVelocity = state.verticalVelocity;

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
        cc.enabled = true;
        verticalVelocity = 0f;

        // Stops remote players seeing you slide across the gap. (If your NGO version lacks this, drop the line.)
        netTransform.Teleport(position, transform.rotation, transform.localScale);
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


    void Simulate(in InputPayload input) {
        transform.rotation = Quaternion.Euler(0f, input.yaw, 0f);

        float speedMult = input.buttons.Has(Buttons.Sprint) ? sprintModifier : 1f;
        Vector2 move = Vector2.ClampMagnitude(input.move, 1f);
        Vector3 dir = transform.right * move.x + transform.forward * move.y;

        if (cc.isGrounded)
        {
            if (verticalVelocity < 0f) verticalVelocity = -2f;
            if (input.buttons.Has(Buttons.Jump))
                verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * Physics.gravity.y);
        }

        verticalVelocity += Physics.gravity.y * Time.fixedDeltaTime;

        Vector3 extra = Vector3.zero;
        if (dashTimeLeft > 0f)
        {
            extra = dashVelocity;
            dashTimeLeft -= Time.fixedDeltaTime;
        }

        Vector3 velocity = dir * (movementSpeed * speedMult) + Vector3.up * verticalVelocity + extra;
        cc.Move(velocity * Time.fixedDeltaTime);
    }
}