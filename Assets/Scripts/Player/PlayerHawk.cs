using Unity.Netcode;
using UnityEngine;

// The Hawkins arm: whether its hawk sits on the hand, is out flying, or is gone. The server decides; every client shows it.
// Does nothing for players without a Hawkins power.
[DefaultExecutionOrder(106)]   // after PlayerHeldItems
public class PlayerHawk : NetworkBehaviour
{
    private enum State : byte { OnHand, Out, Gone }

    private readonly NetworkVariable<State> state = new();
    private readonly NetworkVariable<byte> percent = new(100);

    private PlayerNetwork net;
    private PlayerBody body;
    private PlayerLoadout loadout;
    private PlayerHeldItems items;
    private PowerController powers;
    private PowerBeams beams;
    private Health health;
    private bool searched, shownAway;

    // Server only
    private Hawk hawk;
    private bool cameHome;
    private float readyAt;

    public HawkSpotEffect Settings { get; private set; }
    public int Slot { get; private set; } = -1;   // the power slot sending it out is on, or -1
    public float Worn => 1f - percent.Value / 100f;
    public Vector3 HandPosition => beams.HandPosition(Slot / 2);

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        body = GetComponent<PlayerBody>();
        loadout = GetComponent<PlayerLoadout>();
        items = GetComponent<PlayerHeldItems>();
        powers = GetComponent<PowerController>();
        beams = GetComponent<PowerBeams>();
        health = GetComponent<Health>();
    }

    private void FindHawk()
    {
        searched = true;
        for (int slot = 0; slot < 4; slot++)
        {
            Power power = PowerController.PowerAt(slot < 2 ? loadout.leftArm : loadout.rightArm, slot % 2);
            if (power == null || power.effects == null) continue;
            foreach (PowerEffect effect in power.effects)
                if (effect is HawkSpotEffect spot) { Settings = spot; Slot = slot; return; }
        }
    }

    // ---------------- Server ----------------

    private bool IsOut => state.Value == State.Out && hawk != null && hawk.IsSpawned;
    private bool CanLeave => Settings != null && state.Value == State.OnHand && Time.time >= readyAt;

    // Out to where they look, or back if it's out already. False if it's resting, gone or on its way back.
    public bool ServerSend(PowerContext ctx)
    {
        if (IsOut) return hawk.ServerCallBack();
        if (!CanLeave) return false;

        float reach = Settings.reach * Mathf.Max(1f, ctx.UserSize);
        Vector3 spot = PlaceObjectEffect.TryHit(ctx.origin, ctx.aim, reach, out RaycastHit hit) ? hit.point + hit.normal : ctx.origin + ctx.aim * reach;
        TakeOff(ctx, spot);
        return true;
    }

    // False if there's nobody to attack
    public bool ServerAttack(PowerContext ctx)
    {
        if (IsOut) return hawk.ServerAttack(ctx.origin, ctx.aim);
        if (!CanLeave) return false;

        Movement target = Hawk.PickTarget(net, Settings, ctx.origin, ctx.origin, ctx.aim);
        if (target == null) return false;
        TakeOff(ctx, target.transform.position);
        hawk.ServerAttack(ctx.origin, ctx.aim);
        return true;
    }

    private void TakeOff(PowerContext ctx, Vector3 spot)
    {
        // From above the hand, unless there's a wall
        float size = ctx.UserSize;
        Vector3 from = ctx.origin, side = ctx.net.transform.right * (Slot < 2 ? -0.35f : 0.35f), to = (side + ctx.net.transform.forward * 0.6f) * size;
        if (!PlaceObjectEffect.TryHit(from, to.normalized, to.magnitude + 0.3f * size, out _)) from += to;

        hawk = Instantiate(Settings.prefab, from, Quaternion.LookRotation(ctx.net.transform.forward));
        hawk.ServerSetUp(this, size, spot);
        hawk.NetworkObject.SpawnWithOwnership(OwnerClientId);   // so it goes away if the player leaves
        cameHome = false;
        state.Value = State.Out;
    }

    // Called by the hawk, just before it despawns
    public void ServerCameHome() => cameHome = true;

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned || Settings == null) return;

        if (IsOut) percent.Value = (byte)Mathf.CeilToInt(hawk.Strength * 100f);
        else if (state.Value == State.Out)   // home, killed, or lost
        {
            hawk = null;
            percent.Value = 100;
            state.Value = cameHome ? State.OnHand : State.Gone;
            float wait = powers.CooldownFor(cameHome ? Settings.restTime : Settings.newHawkTime);
            readyAt = Time.time + wait;
            for (int slot = Slot / 2 * 2; slot < Slot / 2 * 2 + 2; slot++)
                net.BroadcastEvent(PlayerEvent.PowerUsed, new Vector3(slot, wait, 0f));   // countdown on the HUD, for both powers
        }
        else if (state.Value == State.Gone && Time.time >= readyAt && !health.IsDead) state.Value = State.OnHand;
    }

    public override void OnNetworkDespawn()
    {
        if (IsServer && hawk != null && hawk.IsSpawned && !NetworkManager.ShutdownInProgress) hawk.NetworkObject.Despawn();
    }

    // ---------------- Every client ----------------

    private void Update()
    {
        if (!IsSpawned || !body.Applied) return;
        if (!searched) FindHawk();
        if (Settings == null) return;

        bool away = state.Value != State.OnHand;
        if (away != shownAway && items.SetAway(Slot / 2, away)) shownAway = away;
    }
}
