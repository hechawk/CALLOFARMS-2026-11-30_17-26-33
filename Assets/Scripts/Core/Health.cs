using System;
using UnityEngine;
using Unity.Netcode;

public class Health : NetworkBehaviour, IDamageable {
    [Tooltip("At normal size")]
    [SerializeField] int maxHealth = 100;
    [Tooltip("How much growing and shrinking changes health. 1 = twice the size has twice the health, 0 = not at all")]
    [SerializeField, Range(0f, 1f)] float sizeEffect = 1f;
    PlayerShield shield;   // optional
    PlayerSaber saber;     // optional
    PlayerFlag flag;       // optional

    SizeModifiable size;   // optional
    float exact;           // server only: health without rounding, so changing size and back loses nothing

    void Awake() {
        shield = GetComponent<PlayerShield>();
        saber = GetComponent<PlayerSaber>();
        flag = GetComponent<PlayerFlag>();
        size = GetComponent<SizeModifiable>();
        if (size != null) size.Changed += OnSizeChanged;
    }

    public override void OnDestroy() {
        if (size != null) size.Changed -= OnSizeChanged;
        base.OnDestroy();
    }

    readonly NetworkVariable<int> max = new(100);   // at their current size
    public NetworkVariable<int> Current = new();
    
    public int Max => max.Value;
    public bool IsDead => Current.Value <= 0;
    public bool ServerIsHurt => !IsDead && exact < max.Value - 0.01f;   // server only

    // Server only. No player can hurt them while this is on, e.g. underground.
    public bool ServerProtected { get; set; }

    // Server only. The bubble they're trapped in: a hit pops it and does nothing else.
    public Bubble ServerBubble { get; set; }

    public event Action<ulong> ServerDied;
    public event Action<DamageInfo, bool> ServerDamaged; // bool = it was lethal
    public event Action<int, int> Changed; // previous, current
    public event Action MaxChanged;

    public override void OnNetworkSpawn() {
        if (IsServer) {
            max.Value = maxHealth;
            SetHealth(maxHealth);
        }

        Current.OnValueChanged += OnCurrentChanged;
        max.OnValueChanged += OnMaxChanged;
        Changed?.Invoke(Current.Value, Current.Value);
    }

    public override void OnNetworkDespawn() {
        Current.OnValueChanged -= OnCurrentChanged;
        max.OnValueChanged -= OnMaxChanged;
    }

    void OnMaxChanged(int previous, int current) => MaxChanged?.Invoke();

    void SetHealth(float value) {
        exact = Mathf.Max(0f, value);
        Current.Value = Mathf.RoundToInt(exact);
    }

    // Bigger players have more health. They keep the same share of it, so growing isn't healing and shrinking never kills.
    void OnSizeChanged(float previous, float scale) {
        if (!IsServer || !IsSpawned || scale <= 0f) return;

        int newMax = Mathf.Max(1, Mathf.RoundToInt(maxHealth * Mathf.LerpUnclamped(1f, scale, sizeEffect)));
        if (newMax == max.Value) return;

        float share = exact / max.Value;
        max.Value = newMax;
        if (IsDead) return;
        exact = share * newMax;
        Current.Value = Mathf.Max(1, Mathf.RoundToInt(exact));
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

        if (ServerBubble != null && info.attackerClientId != ulong.MaxValue) { ServerBubble.ServerPop(); return false; }

        // Before the shield, so allies don't wear it out. They can pop a bubble to free someone.
        if (PlayerTeam.IsFriendly(info.attackerClientId, this)) return false;

        if (flag != null && info.attackerClientId != ulong.MaxValue && flag.ServerBlocks(info)) return false;

        if (shield != null && info.attackerClientId != ulong.MaxValue && shield.ServerAbsorb(info.from, info.amount)) return false;

        if (saber != null && info.shot && info.attackerClientId != ulong.MaxValue && saber.ServerDeflects(info.from)) return false;

        SetHealth(Current.Value - info.amount <= 0 ? 0f : Mathf.Max(1f, exact - info.amount));

        ServerDamaged?.Invoke(info, Current.Value == 0);
        if (Current.Value == 0) ServerDied?.Invoke(info.attackerClientId);
        return true;
    }

    public void ServerHeal(float amount) {
        if (!IsServer || IsDead) return;
        SetHealth(Mathf.Min(max.Value, exact + amount));
    }

    public void ServerResetHealth() {
        if (!IsServer) return;
        SetHealth(max.Value);
    }
}