using System;
using UnityEngine;
using Unity.Netcode;

public class Health : NetworkBehaviour, IDamageable {
    [SerializeField] int maxHealth = 100;
    PlayerShield shield;   // optional

    void Awake() => shield = GetComponent<PlayerShield>();

    public NetworkVariable<int> Current = new();
    
    public int Max => maxHealth;
    public bool IsDead => Current.Value <= 0;

    // Server only. No player can hurt them while this is on, e.g. underground.
    public bool ServerProtected { get; set; }

    public event Action<ulong> ServerDied;
    public event Action<DamageInfo, bool> ServerDamaged; // bool = it was lethal
    public event Action<int, int> Changed; // previous, current

    public override void OnNetworkSpawn() {
        if (IsServer) Current.Value = maxHealth;

        Current.OnValueChanged += OnCurrentChanged;
        Changed?.Invoke(Current.Value, Current.Value);
    }

    public override void OnNetworkDespawn() {
        Current.OnValueChanged -= OnCurrentChanged;
    }

    void OnCurrentChanged(int previous, int current) {
        Changed?.Invoke(previous, current);
    }

    public bool ServerTakeDamage(in DamageInfo info) {
        if (!IsServer || IsDead || info.amount <= 0) return false;
        if (ServerProtected && info.attackerClientId != ulong.MaxValue) return false;   // falling out of the map still kills

        // No damage before the match starts or after it ends
        var match = MatchManager.Instance;
        if (match != null && match.State.Value != MatchState.Running) return false;

        if (shield != null && info.attackerClientId != ulong.MaxValue && shield.ServerAbsorb(info.from, info.amount)) return false;

        // extra rules here : friendly fire and stuff, match setting maybe?

        Current.Value = Mathf.Max(0, Current.Value - info.amount);

        ServerDamaged?.Invoke(info, Current.Value == 0);
        if (Current.Value == 0) ServerDied?.Invoke(info.attackerClientId);
        return true;
    }

    public void ServerResetHealth() {
        if (!IsServer) return;
        Current.Value = maxHealth;
    }
}