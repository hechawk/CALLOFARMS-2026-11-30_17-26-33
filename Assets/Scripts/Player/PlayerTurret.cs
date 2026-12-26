using Unity.Netcode;
using UnityEngine;

// The turret of the Turret arm. It has one health and size, carried or on the ground, and shoots by itself in both.
// The server runs it; every client shows it. Does nothing for players without a Turret Place power.
[DefaultExecutionOrder(106)]   // after PlayerHeldItems
public class PlayerTurret : NetworkBehaviour
{
    private enum State : byte { Carried, Placed, Broken }

    [SerializeField] private Transform eye;
    [SerializeField] private PowerBeam tracerPrefab;

    private readonly NetworkVariable<State> state = new();
    private readonly NetworkVariable<byte> percent = new(100);
    private readonly NetworkVariable<float> size = new(1f);

    private PlayerNetwork net;
    private PlayerBody body;
    private PlayerLoadout loadout;
    private PlayerHeldItems items;
    private PowerBeams beams;
    private Movement movement;
    private Health health;
    private PlayerDisarm disarm;

    private bool searched, shownAway;
    private SmoothSize shownSize;
    private PowerBeam tracer;

    // Server only
    private TurretGun gun;
    private Turret placed;
    private float strength = 1f;   // 0 = broken, 1 = full
    private float rebuiltAt;
    private Vector3 aim = Vector3.forward;

    public TurretPlaceEffect Settings { get; private set; }
    public int Slot { get; private set; } = -1;   // the power slot placing it is on, or -1
    public float Worn => 1f - percent.Value / 100f;
    public float Size => size.Value;
    public bool IsCarried => Settings != null && state.Value == State.Carried;
    public Vector3 HandPosition => beams.HandPosition(Slot / 2);

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        body = GetComponent<PlayerBody>();
        loadout = GetComponent<PlayerLoadout>();
        items = GetComponent<PlayerHeldItems>();
        beams = GetComponent<PowerBeams>();
        movement = GetComponent<Movement>();
        health = GetComponent<Health>();
        disarm = GetComponent<PlayerDisarm>();
        net.ServerInputProcessed += OnServerInput;
        disguise = GetComponent<PlayerDisguise>();
    }

    public override void OnDestroy()
    {
        net.ServerInputProcessed -= OnServerInput;
        if (tracer != null) Destroy(tracer.gameObject);
        base.OnDestroy();
    }

    private PlayerDisguise disguise;

    private void FindTurret()
    {
        searched = true;
        shownSize.Set(1f);
        for (int slot = 0; slot < 4; slot++)
        {
            Power power = PowerController.PowerAt(slot < 2 ? loadout.leftArm : loadout.rightArm, slot % 2);
            if (power == null || power.effects == null) continue;
            foreach (PowerEffect effect in power.effects)
                if (effect is TurretPlaceEffect turret) { Settings = turret; Slot = slot; gun = new TurretGun(turret, net); return; }
        }
    }

    // ---------------- Server ----------------

    public void ServerPlaced(Turret turret)
    {
        placed = turret;
        placed.ServerSetUp(this, Settings, size.Value);
        gun.Forget();
        state.Value = State.Placed;
    }

    // False if it isn't out
    public bool ServerCallBack()
    {
        if (state.Value != State.Placed || placed == null) return false;
        placed.ServerReturn();
        return true;
    }

    // Its owner and their allies can't hurt it, so an airstrike next to it is fine
    public bool ServerDamagePlaced(Turret turret, in DamageInfo info)
    {
        if (turret != placed || state.Value != State.Placed || info.amount <= 0 || info.attackerClientId == OwnerClientId || PlayerTeam.IsFriendly(info.attackerClientId, this)) return false;
        strength -= info.amount / (Settings.health * size.Value);
        if (strength > 0f) return true;

        state.Value = State.Broken;
        float wait = GetComponent<PowerController>().CooldownFor(Settings.rebuildTime);
        rebuiltAt = Time.time + wait;
        placed.NetworkObject.Despawn();
        placed = null;
        net.BroadcastEvent(PlayerEvent.PowerUsed, new Vector3(Slot, wait, 0f));   // countdown on the HUD
        return true;
    }

    // It keeps the same share of its health
    public void ServerResize(in SizeInfo info)
    {
        if (!IsServer) return;
        SetSize(info.Apply(size.Value));
    }

    private void SetSize(float value)
    {
        size.Value = value;
        if (placed != null) placed.ServerSetSize(value);
    }

    private void OnServerInput(InputPayload input) =>
        aim = Quaternion.Euler(Mathf.Clamp(input.pitch, -85f, 85f), input.yaw, 0f) * Vector3.forward;

    private void FixedUpdate()
    {
        if (!IsSpawned || !IsServer || Settings == null) return;

        if (state.Value == State.Placed && placed == null) state.Value = State.Carried;   // it's back
        else if (state.Value == State.Broken && Time.time >= rebuiltAt) Renew();
        else if (state.Value == State.Carried && health.IsDead) Renew();

        if (state.Value == State.Carried) ShootFromHand();
        percent.Value = (byte)Mathf.CeilToInt(Mathf.Clamp01(strength) * 100f);
    }

    private void Renew()
    {
        strength = 1f;
        SetSize(1f);
        state.Value = State.Carried;
    }

    private void ShootFromHand()
    {
        if (movement.Stopped) return;
        gun.Advance(Time.fixedDeltaTime);
        if (health.IsDead || !movement.CanAct || disarm.IsTaken(Slot / 2) || disguise.IsOn) { gun.Forget(); return; }
        if (!gun.Track(eye.position, aim, Settings.carriedAngle, null) || !gun.TryFire(Settings.carriedInterval)) return;
        ShotRpc(gun.Shoot(eye.position, gun.AimPoint - eye.position, size.Value, null));
    }

    // ---------------- Every client ----------------

    private void Update()
    {
        if (!IsSpawned || !body.Applied) return;
        if (!searched) FindTurret();
        if (Settings == null || !items.Ready) return;

        bool away = state.Value != State.Carried;
        if (away != shownAway && items.SetAway(Slot / 2, away)) shownAway = away;
        if (shownSize.MoveTowards(size.Value)) items.SetSize(Slot / 2, shownSize.Shown);
    }

    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Unreliable)]
    private void ShotRpc(Vector3 end)
    {
        if (Settings == null) return;
        if (tracer == null) tracer = Instantiate(tracerPrefab);
        tracer.Fire(Muzzle, end);
    }

    // The turret's head is just above the hand
    private Vector3 Muzzle() => HandPosition + eye.up * (0.12f * size.Value * transform.lossyScale.y);
}
