using UnityEngine;

public class PowerController : MonoBehaviour
{
    [SerializeField] PlayerLoadout playerLoadout;

    [SerializeField] Transform eye;
    [SerializeField] bool autoReload = true;
    [Tooltip("How much the player's size changes their cooldowns. 0 = not at all, 0.5 = twice the size waits 1.5 times as long, 1 = twice as long. Small players wait less.")]
    [SerializeField, Range(0f, 1f)] float sizeEffect = 0.5f;

    const float MinCooldownToShow = 0.5f;

    const int Hands = 2, ButtonsPerHand = 2, Slots = Hands * ButtonsPerHand;
    static int Slot(int hand, int button) => hand * ButtonsPerHand + button;

    Health health;
    Movement movement;
    PlayerDisarm disarm;
    PlayerDisguise disguise;
    PlayerSmoke smoke;
    PlayerSpotter spotter;
    SizeModifiable size;
    PlayerNetwork net;
    InputSystem_Actions controls;

    // Owner only
    readonly bool[] queued = new bool[2];   // 0 = left click, 1 = right click
    readonly bool[] queuedLeft = new bool[2];   // Q and E, with a two-handed arm
    int activeHand;                         // 0 or 1, ALWAYS a hand index

    // Server only
    readonly Power[] equipped = new Power[Slots];
    readonly bool[] reloading = new bool[Slots];
    readonly float[] reloadEnd = new float[Slots];
    readonly float[] nextUse = new float[Slots];
    int chargingSlot = -1;                  // only one power charges at a time
    float chargeStart;
    float serverClock;
    Buttons prev;

    static readonly Buttons[] ClickBit = { Buttons.LeftClick, Buttons.RightClick };
    static readonly Buttons[] LeftPowerBit = { Buttons.LeftPower1, Buttons.LeftPower2 };

    public int ActiveHand => activeHand;
    public Vector3 EyePosition => eye.position;

    // Server only: a gun that was picked up, instead of the arm's own powers. It has one magazine and can't be reloaded.
    readonly bool[] foundGun = new bool[Hands];
    readonly float[] gunSize = { 1f, 1f };      // compared to the player; its bullets hurt more or less
    readonly float[] heldAt = new float[Hands];
    readonly Power[] putAway = new Power[Slots];
    readonly float[] putAwayUntil = new float[Slots];

    public bool HoldsFoundGun(int hand) => foundGun[hand];
    public bool ServerJustHeld(int hand) => serverClock <= heldAt[hand] + 0.001f;   // by the same click

    public void ServerHoldGun(int hand, Power gun, int ammo, float size)
    {
        if (!net.IsServer || foundGun[hand]) return;
        const float drawTime = 0.3f;
        for (int b = 0; b < ButtonsPerHand; b++)
        {
            int slot = Slot(hand, b);
            putAway[slot] = equipped[slot];
            putAwayUntil[slot] = nextUse[slot];
            equipped[slot] = b == 0 ? gun : null;
            nextUse[slot] = serverClock + drawTime;
            reloading[slot] = false;
            net.BroadcastEvent(PlayerEvent.PowerUsed, new Vector3(slot, 0.01f, 0f));   // the HUD stops showing the old cooldown
        }
        foundGun[hand] = true;
        gunSize[hand] = size;
        heldAt[hand] = serverClock;
        SetAmmo(Slot(hand, 0), ammo);
    }

    public void ServerPutGunAway(int hand)
    {
        if (!net.IsServer || !foundGun[hand]) return;
        foundGun[hand] = false;
        gunSize[hand] = 1f;
        for (int b = 0; b < ButtonsPerHand; b++)
        {
            int slot = Slot(hand, b);
            equipped[slot] = putAway[slot];
            nextUse[slot] = Mathf.Max(putAwayUntil[slot], serverClock + 0.2f);
            net.BroadcastEvent(PlayerEvent.PowerUsed, new Vector3(slot, Mathf.Max(0.01f, putAwayUntil[slot] - serverClock), 0f));
        }
        RefillHand(hand);
    }

    // How long a cooldown is at the player's current size. Very short ones, like a gun's fire rate or a held beam, stay the same.
    // Also right on other clients.
    public float CooldownFor(float seconds) =>
        seconds < MinCooldownToShow ? seconds : seconds * Mathf.LerpUnclamped(1f, size.Current.Value, sizeEffect);

    public event System.Action LeftClicked;   // owner only

    // Hand that is aiming down its sights, or -1. Known by the owner and the server; everyone else gets it from the pose.
    public int AimingHand { get; private set; } = -1;
    readonly float[] shownReloadEnd = new float[Hands];   // from the reload event, so the owner knows too

    void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        health = GetComponent<Health>();
        movement = GetComponent<Movement>();
        disarm = GetComponent<PlayerDisarm>();
        disguise = GetComponent<PlayerDisguise>();
        smoke = GetComponent<PlayerSmoke>();
        spotter = GetComponent<PlayerSpotter>();
        size = GetComponent<SizeModifiable>();
        controls = new InputSystem_Actions();
        playerLoadout = GetComponent<PlayerLoadout>();

        net.Spawned += OnSpawned;
        net.Despawned += OnDespawned;
        net.CollectInput += OnCollectInput;
        net.ServerInputProcessed += OnServerInput;
        net.ServerActionReceived += OnServerAction;
        net.ClientEventReceived += OnClientEvent;
    }

    void OnDestroy()
    {
        net.Spawned -= OnSpawned;
        net.Despawned -= OnDespawned;
        net.CollectInput -= OnCollectInput;
        net.ServerInputProcessed -= OnServerInput;
        net.ServerActionReceived -= OnServerAction;
        net.ClientEventReceived -= OnClientEvent;

        controls.Player.Disable();
        controls.Dispose();
    }

    public static Power PowerAt(BodyPart part, int i) =>
        part != null && part.powers != null && i < part.powers.Length ? part.powers[i] : null;

    // The gun an arm holds, or null
    public static GunView GunIn(BodyPart part)
    {
        for (int b = 0; b < ButtonsPerHand; b++)
        {
            var p = PowerAt(part, b);
            if (p != null && p.gunPrefab != null) return p.gunPrefab;
        }
        return null;
    }

    // Right click aims, but only if the arm has a gun and nothing else on right click
    int AimHand(int hand, bool held)
    {
        if (!held || Time.time < shownReloadEnd[hand] || !movement.CanAct || disarm.IsTaken(hand) || disguise.IsObject || (health != null && health.IsDead)) return -1;
        var part = hand == 0 ? playerLoadout.leftArm : playerLoadout.rightArm;
        return PowerAt(part, 1) == null && GunIn(part) != null ? hand : -1;
    }

    void OnSpawned()
    {
        if (net.IsOwner) controls.Player.Enable();
        if (net.IsServer)
        {
            ServerEquip(0, 0, PowerAt(playerLoadout.leftArm, 0));
            ServerEquip(0, 1, PowerAt(playerLoadout.leftArm, 1));
            ServerEquip(1, 0, PowerAt(playerLoadout.rightArm, 0));
            ServerEquip(1, 1, PowerAt(playerLoadout.rightArm, 1));
        }
    }

    void Update()
    {
        if (net.IsOwner) AimingHand = AimHand(activeHand, !PauseMenu.IsOpen && controls.Player.AttackRight.IsPressed());
        if (!net.IsOwner || PauseMenu.IsOpen) return;

        if (playerLoadout.TwoHanded)
        {
            // Nothing to switch to, so these are the left arm's powers
            activeHand = 1;
            if (controls.Player.EquipLeftHand.WasPressedThisFrame())  queuedLeft[0] = true;
            if (controls.Player.EquipRightHand.WasPressedThisFrame()) queuedLeft[1] = true;
        }
        else
        {
            if (controls.Player.EquipLeftHand.WasPressedThisFrame())  activeHand = 0;
            if (controls.Player.EquipRightHand.WasPressedThisFrame()) activeHand = 1;
        }

        if (controls.Player.AttackLeft.WasPressedThisFrame())  { queued[0] = true; LeftClicked?.Invoke(); }
        if (controls.Player.AttackRight.WasPressedThisFrame()) queued[1] = true;

        if (controls.Player.Reload.WasPressedThisFrame())
            net.SendAction(PlayerAction.Reload, 1 << activeHand);
    }

    void OnCollectInput(ref InputPayload input)
    {
        bool open = PauseMenu.IsOpen;
        bool left  = !open && (queued[0] || controls.Player.AttackLeft.IsPressed());
        bool right = !open && (queued[1] || controls.Player.AttackRight.IsPressed());

        input.buttons = input.buttons
            .Set(Buttons.LeftClick, left)
            .Set(Buttons.RightClick, right)
            .Set(Buttons.RightHandActive, activeHand == 1);   // NEW enum flag

        if (playerLoadout.TwoHanded)
            input.buttons = input.buttons
                .Set(Buttons.LeftPower1, !open && (queuedLeft[0] || controls.Player.EquipLeftHand.IsPressed()))
                .Set(Buttons.LeftPower2, !open && (queuedLeft[1] || controls.Player.EquipRightHand.IsPressed()));

        queued[0] = queued[1] = queuedLeft[0] = queuedLeft[1] = false;
    }

    void OnServerInput(InputPayload input)
    {
        if (movement.Stopped) return;   // cooldowns, reloads and charges wait too

        serverClock += Time.fixedDeltaTime;

        // Finish reloads on every slot, regardless of what's being fired.
        for (int s = 0; s < Slots; s++)
        {
            if (reloading[s] && serverClock >= reloadEnd[s])
            {
                reloading[s] = false;
                if (equipped[s] != null) SetAmmo(s, equipped[s].magazineSize);
            }
        }

        int hand = input.buttons.Has(Buttons.RightHandActive) ? 1 : 0;
        if (!net.IsOwner) AimingHand = AimHand(hand, input.buttons.Has(Buttons.RightClick));
        Buttons before = prev;
        prev = input.buttons;               // update first so early returns can't skip it

        // Switching hands, dying or reloading drops the charge
        if (chargingSlot >= 0 && (chargingSlot / ButtonsPerHand != hand || reloading[chargingSlot] || disarm.IsTaken(hand) || !movement.CanAct || (health != null && health.IsDead)))
            CancelCharge();

        for (int button = 0; button < ButtonsPerHand; button++)
        {
            bool held = input.buttons.Has(ClickBit[button]);
            bool edge = held && !before.Has(ClickBit[button]);
            TryUse(Slot(hand, button), held, edge, input);
        }

        if (!playerLoadout.TwoHanded) return;
        for (int button = 0; button < ButtonsPerHand; button++)
        {
            bool held = input.buttons.Has(LeftPowerBit[button]);
            TryUse(Slot(0, button), held, held && !before.Has(LeftPowerBit[button]), input);
        }
    }

    void TryUse(int slot, bool held, bool edge, InputPayload input)
    {
        if ((health != null && health.IsDead) || !movement.CanAct || disarm.IsTaken(slot / ButtonsPerHand)) return;

        if (net.Fists[slot / ButtonsPerHand] != null) return;   // the hand is on its way

        var power = equipped[slot];
        if (power == null) return;

        if (chargingSlot >= 0)
        {
            if (slot == chargingSlot && !held) ReleaseCharge(power, input);
            return;   // the hand is busy
        }

        if (!(power.trigger == TriggerMode.Press ? edge : held)) return;
        if (reloading[slot] || serverClock < nextUse[slot]) return;

        int cost = Mathf.Max(1, power.cost);
        if (power.usesAmmo && GetAmmo(slot) < cost)
        {
            if (autoReload) StartReload(slot);
            else if (edge) net.BroadcastEvent(PlayerEvent.DryFired, new Vector3(slot, 0f, 0f));
            return;
        }

        // Anything else than another disguise gives them away
        if (!System.Array.Exists(power.effects, e => e is DisguiseEffect)) disguise.ServerReveal();
        if (!System.Array.Exists(power.effects, e => e is PuffEffect or BlowSmokeEffect)) smoke.ServerReveal();

        if (power.trigger == TriggerMode.Charge)
        {
            chargingSlot = slot;
            chargeStart = serverClock;
            net.BroadcastEvent(PlayerEvent.ChargeStarted, new Vector3(slot, 0f, 0f));
            return;
        }

        Use(slot, power, input, 1f);
    }

    void ReleaseCharge(Power power, InputPayload input)
    {
        float charge = Mathf.Clamp01((serverClock - chargeStart) / Mathf.Max(0.05f, power.chargeTime));
        if (charge >= power.minCharge) smoke.ServerReveal();   // starting it did too, but that can be a while ago
        if (charge < power.minCharge || !Use(chargingSlot, power, input, charge)) CancelCharge();
        chargingSlot = -1;
    }

    void CancelCharge()
    {
        net.BroadcastEvent(PlayerEvent.ChargeCancelled, new Vector3(chargingSlot, 0f, 0f));
        chargingSlot = -1;
    }

    // Returns false if an effect cancelled it
    bool Use(int slot, Power power, InputPayload input, float charge)
    {
        float pitch = Mathf.Clamp(input.pitch, -85f, 85f);
        var ctx = new PowerContext
        {
            net = net,
            ownerClientId = net.OwnerClientId,
            origin = eye.position,
            point = eye.position,
            from = eye.position,
            aim = Quaternion.Euler(pitch, input.yaw, 0f) * Vector3.forward,
            charge = charge,
            hand = slot / ButtonsPerHand,
            slot = slot,
            animateSlot = slot,
            size = gunSize[slot / ButtonsPerHand],
            shot = power.gunPrefab != null || power.beamPrefab != null
        };
        spotter.ServerImprove(ctx);
        smoke.ServerImprove(ctx);
        power.ServerUse(ctx);
        if (ctx.cancelled) return false;   // nothing happened, so it costs nothing

        if (power.usesAmmo) SetAmmo(slot, GetAmmo(slot) - Mathf.Max(1, power.cost));
        float cooldown = CooldownFor(power.cooldown);
        if (!ctx.cooldownLater) nextUse[slot] = serverClock + cooldown;
        if (ctx.animateSlot >= 0) net.BroadcastEvent(PlayerEvent.ShotFired, new Vector3(ctx.animateSlot, 0f, 0f));   // plays the cast animation
        if (!ctx.cooldownLater && power.cooldown >= MinCooldownToShow) net.BroadcastEvent(PlayerEvent.PowerUsed, new Vector3(slot, cooldown, 0f));
        if (power.beamPrefab != null) net.BroadcastBeam(slot, ctx.point, ctx.friendlyBeam);   // the raycast moved point to what it hit
        if (power.gunPrefab != null && power.gunPrefab.Tracer != null)
        {
            if (ctx.bulletEnds.Count == 0) ctx.bulletEnds.Add(ctx.point);
            net.BroadcastBullets(slot, ctx.bulletEnds.ToArray());
        }
        return true;
    }

    // For a power that has just finished
    public void ServerStartCooldown(int slot)
    {
        if (equipped[slot] != null) ServerStartCooldown(slot, equipped[slot].cooldown);
    }

    // seconds: at normal size
    public void ServerStartCooldown(int slot, float seconds)
    {
        if (!net.IsServer || equipped[slot] == null) return;
        float cooldown = CooldownFor(seconds);
        nextUse[slot] = serverClock + cooldown;
        if (seconds >= MinCooldownToShow) net.BroadcastEvent(PlayerEvent.PowerUsed, new Vector3(slot, cooldown, 0f));
    }

    // Shows on the HUD that this hand can't be used for a while. 0 = shows its real cooldowns again. PlayerDisarm does the blocking.
    public void ServerShowBlocked(int hand, float seconds)
    {
        for (int b = 0; b < ButtonsPerHand; b++)
        {
            int slot = Slot(hand, b);
            if (equipped[slot] == null) continue;
            if (reloading[slot]) reloadEnd[slot] += seconds;   // carries on when the gun is back
            float left = Mathf.Max(seconds, nextUse[slot] - serverClock, 0.01f);
            net.BroadcastEvent(PlayerEvent.PowerUsed, new Vector3(slot, left, 0f));
        }
    }

    void OnServerAction(PlayerAction action, int arg)
    {
        if ((health != null && health.IsDead) || !movement.CanAct || movement.Stopped) return;
        if (action != PlayerAction.Reload) return;
        for (int hand = 0; hand < Hands; hand++)
            if ((arg & (1 << hand)) != 0 && !disarm.IsTaken(hand))
                for (int b = 0; b < ButtonsPerHand; b++)
                    StartReload(Slot(hand, b));
    }

    void StartReload(int slot)
    {
        var power = equipped[slot];
        if (power == null || !power.usesAmmo || reloading[slot] || foundGun[slot / ButtonsPerHand]) return;
        if (GetAmmo(slot) >= power.magazineSize) return;
        reloading[slot] = true;
        reloadEnd[slot] = serverClock + power.reloadTime;
        net.BroadcastEvent(PlayerEvent.ReloadStarted, new Vector3(slot, 0f, 0f)); // slot, not hand now
    }

    public void ServerEquip(int hand, int button, Power power)
    {
        int slot = Slot(hand, button);
        equipped[slot] = power;
        nextUse[slot] = serverClock;
        reloading[slot] = false;
        RefillHand(hand);
    }

    // A hand's powers share one magazine, sized by its first ammo power (the HUD uses the same rule).
    void RefillHand(int hand)
    {
        int ammo = 0;
        for (int b = 0; b < ButtonsPerHand; b++)
        {
            var p = equipped[Slot(hand, b)];
            if (p != null && p.usesAmmo) { ammo = p.magazineSize; break; }
        }
        SetAmmo(Slot(hand, 0), ammo);
    }

    void OnDespawned() => controls.Player.Disable();

    // ---------------- Ammo storage (lives in the hub) ----------------

    // Slots 0-1 are the left hand, 2-3 are the right hand.
    // Both powers in a hand share that hand's magazine, using your existing two variables.
    int GetAmmo(int slot) => slot / 2 == 0 ? net.AmmoLeft.Value : net.AmmoRight.Value;

    void SetAmmo(int slot, int value)
    {
        if (slot / 2 == 0) net.AmmoLeft.Value = value;
        else net.AmmoRight.Value = value;
    }

    // ---------------- Every client: cosmetics only ----------------

    void OnClientEvent(PlayerEvent e, Vector3 data)
    {
        if (e == PlayerEvent.ReloadStarted)
        {
            int slot = Mathf.RoundToInt(data.x);
            int hand = slot / 2;
            var power = PowerAt(hand == 0 ? playerLoadout.leftArm : playerLoadout.rightArm, slot % ButtonsPerHand);
            if (power != null) shownReloadEnd[hand] = Time.time + power.reloadTime;   // PlayerGuns plays the animation
        }
    }

    // Server only. Refills magazines, leaves cooldowns alone.
    public void ServerResetAmmo()
    {
        if (!net.IsServer) return;

        if (chargingSlot >= 0) CancelCharge();
        for (int s = 0; s < Slots; s++) reloading[s] = false;
        for (int h = 0; h < Hands; h++) shownReloadEnd[h] = 0f;
        for (int hand = 0; hand < Hands; hand++) RefillHand(hand);
    }
}