using UnityEngine;

public class PowerController : MonoBehaviour
{
    [Header("Left hand")]
    [SerializeField] Power leftPowerL;
    [SerializeField] Power leftPowerR;
    [Header("Right hand")]
    [SerializeField] Power rightPowerL;
    [SerializeField] Power rightPowerR;

    [SerializeField] Transform eye;
    [SerializeField] bool autoReload = true;

    const int Hands = 2, ButtonsPerHand = 2, Slots = Hands * ButtonsPerHand;
    static int Slot(int hand, int button) => hand * ButtonsPerHand + button;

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

    void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        controls = new InputSystem_Actions();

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
    }

    void OnSpawned()
    {
        if (net.IsOwner) controls.Player.Enable();
        if (net.IsServer)
        {
            ServerEquip(0, 0, leftPowerL);
            ServerEquip(0, 1, leftPowerR);
            ServerEquip(1, 0, rightPowerL);
            ServerEquip(1, 1, rightPowerR);
        }
    }

    void Update()
    {
        if (!net.IsOwner) return;

        if (controls.Player.EquipLeftHand.WasPressedThisFrame())  activeHand = 0;
        if (controls.Player.EquipRightHand.WasPressedThisFrame()) activeHand = 1;

        if (controls.Player.AttackLeft.WasPressedThisFrame())  queued[0] = true;
        if (controls.Player.AttackRight.WasPressedThisFrame()) queued[1] = true;

        if (controls.Player.Reload.WasPressedThisFrame())
            net.SendAction(PlayerAction.Reload, 1 << activeHand);
    }

    void OnCollectInput(ref InputPayload input)
    {
        bool left  = queued[0] || controls.Player.AttackLeft.IsPressed();
        bool right = queued[1] || controls.Player.AttackRight.IsPressed();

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
        SetAmmo(slot, power != null && power.usesAmmo ? power.magazineSize : 0);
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
}