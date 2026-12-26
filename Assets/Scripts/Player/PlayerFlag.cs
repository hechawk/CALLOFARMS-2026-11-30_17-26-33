using Unity.Netcode;
using UnityEngine;

// The White Flag: nobody can hurt someone who is waving it, or who is near a planted one of their side. The server decides.
// Every player has it, because it also shows the glow on whoever is protected.
[DefaultExecutionOrder(1000)]   // after the animations have moved the body
public class PlayerFlag : NetworkBehaviour
{
    [Tooltip("Drawn over someone who can't be hurt")]
    [SerializeField] private Material glow;

    private readonly NetworkVariable<bool> waving = new();
    private readonly NetworkVariable<bool> planted = new();
    private readonly NetworkVariable<bool> safe = new();

    private PlayerNetwork net;
    private Health health;
    private PowerController powers;
    private PlayerHeldItems items;
    private PlayerBody body;
    private PlayerLoadout loadout;
    private Movement movement;
    private PlayerDisarm disarm;
    private PlayerDisguise disguise;
    private Tempo tempo;
    private PlayerSmoke smoke;

    // Server only
    private FlagWaveEffect used;
    private int usedSlot;
    private float waved, blockedAt;
    private PlantedFlag flag;

    // Every client
    private FlagWaveEffect settings;
    private bool searched, shownAway;
    private float shownWaved;
    private SeeThroughCopy look;

    private const float BlockGap = 0.08f;

    // The power slot of waving, or -1
    public int Slot { get; private set; } = -1;
    public float Worn => waving.Value && settings != null ? Mathf.Clamp01(shownWaved / settings.seconds) : 0f;   // how much of the time is used up
    public bool IsWaving => waving.Value;
    public bool IsProtected => safe.Value;

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        health = GetComponent<Health>();
        powers = GetComponent<PowerController>();
        items = GetComponent<PlayerHeldItems>();
        body = GetComponent<PlayerBody>();
        loadout = GetComponent<PlayerLoadout>();
        movement = GetComponent<Movement>();
        disarm = GetComponent<PlayerDisarm>();
        disguise = GetComponent<PlayerDisguise>();
        tempo = GetComponent<Tempo>();
        smoke = GetComponent<PlayerSmoke>();
        net.ServerInputProcessed += OnServerInput;
    }

    public override void OnDestroy()
    {
        net.ServerInputProcessed -= OnServerInput;
        look?.Destroy();
        base.OnDestroy();
    }

    public override void OnNetworkDespawn() => ShowGlow(false);

    // ---------------- Server ----------------

    // Called again and again while the button is held
    public bool ServerWave(FlagWaveEffect effect, int slot)
    {
        if (!IsServer || planted.Value || health.IsDead || !movement.CanAct) return false;
        if (waving.Value) return true;
        used = effect;
        usedSlot = slot;
        waved = 0f;
        waving.Value = true;
        return true;
    }

    public void ServerPlanted(PlantedFlag placed)
    {
        StopWaving();
        flag = placed;
        planted.Value = true;
    }

    // True if a hit does nothing to them
    public bool ServerBlocks(in DamageInfo info)
    {
        if (!IsSafe()) return false;
        if (Time.time >= blockedAt + BlockGap)
        {
            blockedAt = Time.time;
            net.BroadcastEvent(PlayerEvent.Blocked, info.hitPoint);   // sparks, see PlayerShield
        }
        return true;
    }

    private bool IsSafe() => !health.IsDead && (waving.Value || PlantedFlag.Protects(this));

    private void OnServerInput(InputPayload input)
    {
        if (!waving.Value) return;
        int hand = input.buttons.Has(Buttons.RightHandActive) ? 1 : 0;
        if (hand != usedSlot / 2 || !input.buttons.Has(usedSlot % 2 == 0 ? Buttons.LeftClick : Buttons.RightClick)) StopWaving();
    }

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned) return;
        if (waving.Value)
        {
            waved += Time.fixedDeltaTime * tempo.Pace;
            if (waved >= used.seconds || health.IsDead || !movement.CanAct || disarm.IsTaken(usedSlot / 2)) StopWaving();
        }
        if (planted.Value && (flag == null || !flag.IsSpawned)) planted.Value = false;
        safe.Value = IsSafe();
    }

    private void StopWaving()
    {
        if (!waving.Value) return;
        waving.Value = false;
        powers.ServerStartCooldown(usedSlot, used.cooldown);
    }

    // ---------------- Every client ----------------

    private void LateUpdate()
    {
        if (!IsSpawned || !body.Applied) return;
        if (!searched) FindFlag();
        shownWaved = waving.Value ? shownWaved + Time.deltaTime * tempo.Pace : 0f;
        if (settings != null && items.Ready && planted.Value != shownAway && items.SetAway(Slot / 2, planted.Value)) shownAway = planted.Value;

        // Your own screen gets a colour instead, see GameHUD. It mustn't give away a disguise, or someone underground or in smoke.
        ShowGlow(safe.Value && !health.IsDead && !disguise.IsOn && !smoke.IsHidden && !movement.Transformed && !(NetworkObject.IsPlayerObject && IsOwner));
        look?.Follow();
    }

    private void FindFlag()
    {
        searched = true;
        for (int slot = 0; slot < 4; slot++)
        {
            Power power = PowerController.PowerAt(slot < 2 ? loadout.leftArm : loadout.rightArm, slot % 2);
            if (power == null || power.effects == null) continue;
            foreach (PowerEffect effect in power.effects)
                if (effect is FlagWaveEffect wave) { settings = wave; Slot = slot; return; }
        }
    }

    private void ShowGlow(bool show)
    {
        if (show == (look != null)) return;
        look?.Destroy();
        look = show ? new SeeThroughCopy(gameObject, glow) : null;
    }
}
