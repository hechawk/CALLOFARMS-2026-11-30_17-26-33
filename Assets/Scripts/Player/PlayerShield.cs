using Unity.Netcode;
using UnityEngine;

// The Combat Shield. The server decides what gets blocked and how worn the shield is; every client shows it.
// It has one strength, shared by blocking and being planted. Does nothing for players without a Shield Block power.
[DefaultExecutionOrder(106)]   // after PlayerHeldItems
public class PlayerShield : NetworkBehaviour
{
    private enum State : byte { Ready, Placed, Broken }

    [SerializeField] private Transform eye;
    [Tooltip("Shown where something is blocked. Set it to not play by itself.")]
    [SerializeField] private ParticleSystem sparksPrefab;
    [SerializeField] private int blockSparks = 12;
    [SerializeField] private int breakSparks = 50;

    private readonly NetworkVariable<State> state = new();
    private readonly NetworkVariable<byte> percent = new(100);
    private readonly NetworkVariable<float> size = new(1f);

    private PlayerNetwork net;
    private PlayerBody body;
    private PlayerLoadout loadout;
    private PlayerHeldItems items;
    private Movement movement;
    private Health health;
    private PlayerDisarm disarm;

    private ShieldBlockEffect settings;
    private ParticleSystem sparks;
    private bool searched, shownAway;
    private SmoothSize shownSize;

    // Server only
    private float strength = 1f;      // 0 = broken, 1 = full
    private float changedAt, brokenUntil, sparkedAt;
    private Vector3 aim = Vector3.forward;
    private PlacedShield placed;
    private float placedStrength;

    private const float SparkGap = 0.08f;

    // The power slot blocking is on, or -1
    public int Slot { get; private set; } = -1;
    public float Worn => 1f - percent.Value / 100f;
    public float Size => size.Value;
    public bool IsReady => settings != null && state.Value == State.Ready;
    public bool ServerBlocking { get; private set; }

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        body = GetComponent<PlayerBody>();
        loadout = GetComponent<PlayerLoadout>();
        items = GetComponent<PlayerHeldItems>();
        movement = GetComponent<Movement>();
        health = GetComponent<Health>();
        disarm = GetComponent<PlayerDisarm>();
        net.ServerInputProcessed += OnServerInput;
        net.ClientEventReceived += OnPlayerEvent;
    }

    public override void OnDestroy()
    {
        net.ServerInputProcessed -= OnServerInput;
        net.ClientEventReceived -= OnPlayerEvent;
        if (sparks != null) Destroy(sparks.gameObject);
        base.OnDestroy();
    }

    private void FindShield()
    {
        searched = true;
        shownSize.Set(1f);
        for (int slot = 0; slot < 4; slot++)
        {
            Power power = PowerController.PowerAt(slot < 2 ? loadout.leftArm : loadout.rightArm, slot % 2);
            if (power == null || power.effects == null) continue;
            foreach (PowerEffect effect in power.effects)
                if (effect is ShieldBlockEffect block) { settings = block; Slot = slot; return; }
        }
    }

    // ---------------- Server: what the powers call ----------------

    public bool ServerBlock()
    {
        if (!IsServer || !IsReady || !movement.CanAct || health.IsDead) return false;
        ServerBlocking = true;
        movement.ServerSetSlowed(settings.walkSpeed);
        return true;
    }

    public void ServerPlaced(PlacedShield shield, float strengthWhenPlaced)
    {
        StopBlocking();
        placed = shield;
        placed.ServerSetUp(this);
        placed.ServerSetSize(size.Value);
        placedStrength = strengthWhenPlaced;
        state.Value = State.Placed;
    }

    // False if it isn't planted
    public bool ServerTakeBack()
    {
        if (state.Value != State.Placed) return false;
        RemovePlaced();
        state.Value = State.Ready;
        changedAt = Time.time;
        return true;
    }

    // ---------------- Server: getting hit ----------------

    // True if the shield is in the way of an attack from there. The hit that breaks it is still blocked.
    public bool ServerAbsorb(Vector3 from, float damage)
    {
        if (!ServerCovers(from)) return false;
        Spark(damage);
        return true;
    }

    // Same for a grow or shrink ray, which changes the shield instead of the player
    public bool ServerAbsorbResize(Vector3 from, in SizeInfo info)
    {
        if (!ServerCovers(from)) return false;
        Spark(0f);
        ServerResize(info);
        return true;
    }

    public void ServerResize(in SizeInfo info)
    {
        if (!IsServer || settings == null) return;
        SetSize(Mathf.Clamp(size.Value + info.sizeStep, settings.minSize, settings.maxSize));
    }

    private void SetSize(float value)
    {
        size.Value = value;
        if (placed != null) placed.ServerSetSize(value);
    }

    // True if it's held up between the player and that point
    public bool ServerCovers(Vector3 from)
    {
        if (!ServerBlocking) return false;
        Vector3 to = from - eye.position;
        return to.sqrMagnitude < 0.01f || Vector3.Angle(to, aim) <= settings.coverAngle * size.Value;
    }

    private void Spark(float damage)
    {
        Vector3 point = eye.position + aim * (0.7f * transform.lossyScale.x);
        if (Time.time >= sparkedAt + SparkGap)
        {
            sparkedAt = Time.time;
            net.BroadcastEvent(PlayerEvent.Blocked, point);
        }
        Wear(damage / settings.strength, point);
    }

    public bool ServerDamagePlaced(PlacedShield shield, float damage)
    {
        if (shield != placed || state.Value != State.Placed) return false;
        Wear(damage / placedStrength, placed.transform.position + placed.transform.up * 0.8f);
        return true;
    }

    private void Wear(float amount, Vector3 point)
    {
        strength -= amount;
        changedAt = Time.time;
        if (strength > 0f) return;

        StopBlocking();
        RemovePlaced();
        strength = 0f;
        SetSize(1f);   // the new one is normal again
        float wait = GetComponent<PowerController>().CooldownFor(settings.breakTime);
        brokenUntil = Time.time + wait;
        state.Value = State.Broken;
        net.BroadcastEvent(PlayerEvent.ShieldBroke, point);
        net.BroadcastEvent(PlayerEvent.PowerUsed, new Vector3(Slot, wait, 0f));   // countdown on the HUD
    }

    private void OnServerInput(InputPayload input)
    {
        aim = Quaternion.Euler(Mathf.Clamp(input.pitch, -85f, 85f), input.yaw, 0f) * Vector3.forward;
        if (!ServerBlocking) return;

        int hand = input.buttons.Has(Buttons.RightHandActive) ? 1 : 0;
        bool held = hand == Slot / 2 && input.buttons.Has(Slot % 2 == 0 ? Buttons.LeftClick : Buttons.RightClick);
        if (!held) StopBlocking();
    }

    private void FixedUpdate()
    {
        if (!IsSpawned || !IsServer || settings == null) return;
        if (health.IsDead && placed == null && size.Value != 1f) SetSize(1f);   // like the player
        if (ServerBlocking && (health.IsDead || !movement.CanAct || disarm.IsTaken(Slot / 2))) StopBlocking();
        if (state.Value == State.Placed && placed == null) state.Value = State.Ready;

        if (ServerBlocking) Wear(settings.drain / settings.strength * Time.fixedDeltaTime, eye.position + aim * 0.7f);
        else if (state.Value == State.Broken && Time.time >= brokenUntil)
        {
            strength = 1f;
            state.Value = State.Ready;
        }
        else if (state.Value == State.Ready && Time.time >= changedAt + settings.rechargeDelay)
            strength = Mathf.Min(1f, strength + settings.recharge / settings.strength * Time.fixedDeltaTime);

        percent.Value = (byte)Mathf.CeilToInt(strength * 100f);
    }

    private void StopBlocking()
    {
        if (!ServerBlocking) return;
        ServerBlocking = false;
        movement.ServerSetSlowed(1f);
    }

    private void RemovePlaced()
    {
        if (placed != null && placed.IsSpawned) placed.NetworkObject.Despawn();
        placed = null;
    }

    // ---------------- Every client ----------------

    private void Update()
    {
        if (!IsSpawned || !body.Applied) return;
        if (!searched) FindShield();
        if (settings == null || !items.Ready) return;

        bool away = state.Value != State.Ready;
        if (away != shownAway && items.SetAway(Slot / 2, away)) shownAway = away;
        if (shownSize.MoveTowards(size.Value)) items.SetSize(Slot / 2, shownSize.Shown);
    }

    private void OnPlayerEvent(PlayerEvent e, Vector3 data)
    {
        if (e != PlayerEvent.Blocked && e != PlayerEvent.ShieldBroke) return;
        if (sparksPrefab == null) return;
        if (sparks == null) sparks = Instantiate(sparksPrefab);   // not on the player, whose own body is hidden from them
        sparks.transform.position = data;
        sparks.Emit(e == PlayerEvent.Blocked ? blockSparks : breakSparks);
    }
}
