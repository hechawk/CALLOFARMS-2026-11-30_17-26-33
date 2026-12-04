using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

public class PlayerNetwork : NetworkBehaviour
{
    public delegate void InputCollector(ref InputPayload input);

    // ---- What modules subscribe to (plain C# events) ----
    public event Action Spawned;
    public event Action Despawned;
    public event InputCollector CollectInput;                  // owner: fill your fields
    public event Action<InputPayload> OwnerInputReady;         // owner: input for this tick is final
    public event Action<InputPayload> ServerInputProcessed;    // server: apply this input
    public event Action<StatePayload> OwnerStateReceived;      // owner client: server's reply
    public event Action<PlayerAction, int> ServerActionReceived; // server: validate and apply
    public event Action<PlayerEvent, Vector3> ClientEventReceived; // all clients: effects only

    // Replicated state that isn't tied to one module.
    public NetworkVariable<float> Pitch = new();
    public NetworkVariable<int> AmmoLeft  = new(0, NetworkVariableReadPermission.Owner);
    public NetworkVariable<int> AmmoRight = new(0, NetworkVariableReadPermission.Owner);
    
    // ---- What modules call ----
    public void SendState(StatePayload s) => StateRpc(s);                       // server only
    public void SendAction(PlayerAction a, int arg = 0) { if (IsOwner) ActionRpc(a, arg); }
    public void BroadcastEvent(PlayerEvent e, Vector3 pos) { if (IsServer) EventRpc(e, pos); }

    // ---- Internals ----
    readonly Queue<InputPayload> serverQueue = new();
    int nextSeq;

    public override void OnNetworkSpawn() => Spawned?.Invoke();
    public override void OnNetworkDespawn() => Despawned?.Invoke();

    void FixedUpdate()
    {
        if (IsOwner)
        {
            var input = new InputPayload { seq = nextSeq++ };
            CollectInput?.Invoke(ref input);    // modules fill in their fields
            OwnerInputReady?.Invoke(input);     // e.g. movement predicts here
            InputRpc(input);                    // host runs this locally
        }

        if (IsServer) ServerStep();
    }

    void ServerStep()
    {
        int steps = serverQueue.Count > 4 ? 2 : 1;   // catch up if inputs bunched up
        for (int i = 0; i < steps && serverQueue.Count > 0; i++)
            ServerInputProcessed?.Invoke(serverQueue.Dequeue());
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    void InputRpc(InputPayload input)
    {
        if (serverQueue.Count < 20) serverQueue.Enqueue(input);   // flood cap
    }

    [Rpc(SendTo.Owner, Delivery = RpcDelivery.Unreliable)]
    void StateRpc(StatePayload s) => OwnerStateReceived?.Invoke(s);

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    void ActionRpc(PlayerAction action, int arg) => ServerActionReceived?.Invoke(action, arg);

    [Rpc(SendTo.ClientsAndHost)]
    void EventRpc(PlayerEvent e, Vector3 pos) => ClientEventReceived?.Invoke(e, pos);
}