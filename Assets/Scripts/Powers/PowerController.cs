using UnityEngine;

public class PowerController : MonoBehaviour
{
    [SerializeField] PlayerLoadout playerLoadout;

    [SerializeField] Transform eye;
    [SerializeField] bool autoReload = true;

    const float MinCooldownToShow = 0.5f;

    const int Hands = 2, ButtonsPerHand = 2, Slots = Hands * ButtonsPerHand;
    static int Slot(int hand, int button) => hand * ButtonsPerHand + button;

    Health health;
    PlayerNetwork net;
    InputSystem_Actions controls;

    // Owner only
    readonly bool[] queued = new bool[2];   // 0 = left click, 1 = right click
    int activeHand;                         // 0 or 1, ALWAYS a hand index

    // Server only
    readonly Power[] equipped = new Power[Slots];
    readonly bool[] reloading = new bool[Slots];
    readonly float[] reloadEnd = new float[Slots];
    readonly float[] nextUse = new float[Slots];
    float serverClock;
    Buttons prev;

    static readonly Buttons[] ClickBit = { Buttons.LeftClick, Buttons.RightClick };

    public int ActiveHand => activeHand;

    void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        health = GetComponent<Health>();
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

    static Power PowerAt(BodyPart part, int i) =>
        part != null && part.powers != null && i < part.powers.Length ? part.powers[i] : null;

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
        if (!net.IsOwner || PauseMenu.IsOpen) return;

        if (controls.Player.EquipLeftHand.WasPressedThisFrame())  activeHand = 0;
        if (controls.Player.EquipRightHand.WasPressedThisFrame()) activeHand = 1;

        if (controls.Player.AttackLeft.WasPressedThisFrame())  queued[0] = true;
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

        queued[0] = queued[1] = false;
    }

    void OnServerInput(InputPayload input)
    {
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
        Buttons before = prev;
        prev = input.buttons;               // update first so early returns can't skip it

        for (int button = 0; button < ButtonsPerHand; button++)
        {
            bool held = input.buttons.Has(ClickBit[button]);
            bool edge = held && !before.Has(ClickBit[button]);
            TryUse(Slot(hand, button), held, edge, input);
        }
    }

    void TryUse(int slot, bool held, bool edge, InputPayload input)
    {
        if (health != null && health.IsDead) return;

        var power = equipped[slot];
        if (power == null) return;
        if (!(power.trigger == TriggerMode.Hold ? held : edge)) return;
        if (reloading[slot] || serverClock < nextUse[slot]) return;

        int cost = Mathf.Max(1, power.cost);
        if (power.usesAmmo && GetAmmo(slot) < cost)
        {
            if (autoReload) StartReload(slot);
            return;
        }

        if (power.usesAmmo) SetAmmo(slot, GetAmmo(slot) - cost);
        nextUse[slot] = serverClock + power.cooldown;
        if (power.cooldown >= MinCooldownToShow) net.BroadcastEvent(PlayerEvent.PowerUsed, new Vector3(slot, power.cooldown, 0f));

        float pitch = Mathf.Clamp(input.pitch, -85f, 85f);
        power.ServerUse(new PowerContext
        {
            net = net,
            ownerClientId = net.OwnerClientId,
            origin = eye.position,
            point = eye.position,
            aim = Quaternion.Euler(pitch, input.yaw, 0f) * Vector3.forward
        });
    }

    void OnServerAction(PlayerAction action, int arg)
    {
        if (health != null && health.IsDead) return;    
        if (action != PlayerAction.Reload) return;
        for (int hand = 0; hand < Hands; hand++)
            if ((arg & (1 << hand)) != 0)
                for (int b = 0; b < ButtonsPerHand; b++)
                    StartReload(Slot(hand, b));
    }

    void StartReload(int slot)
    {
        var power = equipped[slot];
        if (power == null || !power.usesAmmo || reloading[slot]) return;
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
            // Play the reload animation and sound for that hand's view prefab.
        }
    }

    // Server only. Refills magazines, leaves cooldowns alone.
    public void ServerResetAmmo()
    {
        if (!net.IsServer) return;

        for (int s = 0; s < Slots; s++) reloading[s] = false;
        for (int hand = 0; hand < Hands; hand++) RefillHand(hand);
    }
}