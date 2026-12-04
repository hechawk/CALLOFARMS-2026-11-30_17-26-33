using UnityEngine;

public class PowerController : MonoBehaviour
{
    [Header("Starting powers (temporary: later these come from a replicated ID)")]
    [SerializeField] Power leftPower;
    [SerializeField] Power rightPower;

    [SerializeField] Transform eye;
    [SerializeField] bool autoReload = true;

    PlayerNetwork net;
    InputSystem_Actions controls;

    // Owner only
    readonly bool[] queued = new bool[2];          // latched clicks: 0 = left, 1 = right

    // Server only
    readonly Power[] equipped = new Power[2];
    readonly bool[] reloading = new bool[2];
    readonly float[] reloadEnd = new float[2];
    readonly float[] nextUse = new float[2];
    float serverClock;
    Buttons prev;

    static readonly Buttons[] HandBit = { Buttons.LeftHand, Buttons.RightHand };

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
            ServerEquip(0, leftPower);
            ServerEquip(1, rightPower);
        }
    }

    void OnDespawned() => controls.Player.Disable();

    // ---------------- Owner: input ----------------

    void Update()
    {
        if (!net.IsOwner) return;

        // Latch clicks per frame so a quick tap between two ticks isn't lost.
        if (controls.Player.AttackLeft.WasPressedThisFrame())  queued[0] = true;
        if (controls.Player.AttackRight.WasPressedThisFrame()) queued[1] = true;

        // One reload key; the argument is a bitmask of hands (1 = left, 2 = right).
        // The server decides which of them actually need a reload.
        if (controls.Player.Reload.WasPressedThisFrame())
            net.SendAction(PlayerAction.Reload, 3);
    }

    void OnCollectInput(ref InputPayload input)
    {
        bool left  = queued[0] || controls.Player.AttackLeft.IsPressed();
        bool right = queued[1] || controls.Player.AttackRight.IsPressed();

        input.buttons = input.buttons
            .Set(Buttons.LeftHand, left)
            .Set(Buttons.RightHand, right);

        queued[0] = queued[1] = false;
    }

    // ---------------- Server: the per-tick step ----------------

    void OnServerInput(InputPayload input)
    {
        serverClock += Time.fixedDeltaTime;

        for (int hand = 0; hand < 2; hand++)
        {
            var power = equipped[hand];
            if (power == null) continue;

            // 1. Finish a reload whose time is up.
            if (reloading[hand] && serverClock >= reloadEnd[hand])
            {
                reloading[hand] = false;
                SetAmmo(hand, power.magazineSize);
            }

            // 2. Did this input trigger the power?
            bool held = input.buttons.Has(HandBit[hand]);
            bool edge = held && !prev.Has(HandBit[hand]);
            if (!(power.trigger == TriggerMode.Hold ? held : edge)) continue;

            // 3. May it fire right now?
            if (reloading[hand]) continue;
            if (serverClock < nextUse[hand]) continue;

            int cost = Mathf.Max(1, power.cost);
            if (power.usesAmmo && GetAmmo(hand) < cost)
            {
                if (autoReload) StartReload(hand);     // tried to fire on empty
                continue;
            }

            // 4. Pay, start the cooldown, run the effects.
            if (power.usesAmmo) SetAmmo(hand, GetAmmo(hand) - cost);
            nextUse[hand] = serverClock + power.cooldown;

            float pitch = Mathf.Clamp(input.pitch, -85f, 85f);   // the client controls this float
            var ctx = new PowerContext
            {
                net = net,
                ownerClientId = net.OwnerClientId,
                origin = eye.position,
                point = eye.position,
                aim = Quaternion.Euler(pitch, input.yaw, 0f) * Vector3.forward
            };
            power.ServerUse(ctx);
        }

        prev = input.buttons;
    }

    // ---------------- Server: discrete requests ----------------

    void OnServerAction(PlayerAction action, int arg)
    {
        if (action != PlayerAction.Reload) return;

        for (int hand = 0; hand < 2; hand++)
            if ((arg & (1 << hand)) != 0) {
                StartReload(hand);
            }
    }

    void StartReload(int hand)
    {
        var power = equipped[hand];
        if (power == null || !power.usesAmmo || reloading[hand]) return;
        if (GetAmmo(hand) >= power.magazineSize) return;           // already full
        Debug.Log("RELOADING");
        reloading[hand] = true;
        reloadEnd[hand] = serverClock + power.reloadTime;
        net.BroadcastEvent(PlayerEvent.ReloadStarted, new Vector3(hand, 0f, 0f));   // hand packed into x for now
    }

    // Call this to change a hand's power (pickup, swap request, etc.).
    public void ServerEquip(int hand, Power power)
    {
        equipped[hand] = power;
        reloading[hand] = false;                       // switching cancels a reload
        nextUse[hand] = serverClock;
        SetAmmo(hand, power != null && power.usesAmmo ? power.magazineSize : 0);
    }

    // ---------------- Every client: cosmetics only ----------------

    void OnClientEvent(PlayerEvent e, Vector3 data)
    {
        if (e == PlayerEvent.ReloadStarted)
        {
            int hand = Mathf.RoundToInt(data.x);
            // Play the reload animation and sound for that hand's view prefab.
        }
        // ShotFired etc. are handled here too, once you add their effects.
    }

    // ---------------- Ammo storage (lives in the hub) ----------------

    int GetAmmo(int hand) => hand == 0 ? net.AmmoLeft.Value : net.AmmoRight.Value;

    void SetAmmo(int hand, int value)
    {
        if (hand == 0) net.AmmoLeft.Value = value;
        else net.AmmoRight.Value = value;
    }
}