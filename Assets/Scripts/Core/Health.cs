using System;
using UnityEngine;
using Unity.Netcode;

public class Health : NetworkBehaviour, IDamageable {
    [SerializeField] int maxHealth = 100;

    public NetworkVariable<int> Current = new();
    
    public int Max => maxHealth;
    public bool IsDead => Current.Value <= 0;

    public event Action<ulong> ServerDied;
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

    public void ServerTakeDamage(in DamageInfo info) {
        if (!IsServer || IsDead || info.amount <= 0) return;

        // extra rules here : friendly fire and stuff, match setting maybe?

        Current.Value = Mathf.Max(0, Current.Value - info.amount);

        if (Current.Value == 0) ServerDied?.Invoke(info.attackerClientId);
    }

    public void ServerResetHealth() {
        if (!IsServer) return;
        Current.Value = maxHealth;
    }
}