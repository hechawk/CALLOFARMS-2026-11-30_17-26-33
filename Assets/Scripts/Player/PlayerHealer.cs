using Unity.Netcode;
using UnityEngine;

// The HP-Gun: healing yourself over time, and how hot the beam is. The server decides.
// Every player has it, because it also shows the particles on whoever is being healed.
public class PlayerHealer : NetworkBehaviour
{
    [Tooltip("Around someone who is being healed. Set it to loop.")]
    [SerializeField] private ParticleSystem healLook;

    private readonly NetworkVariable<bool> healed = new();
    private readonly NetworkVariable<byte> heatPercent = new(0, NetworkVariableReadPermission.Owner);

    private Health health;
    private PowerController powers;
    private PlayerBody body;
    private PlayerLoadout loadout;
    private Tempo tempo;

    // Server only
    private float healLeft, healPerSecond;
    private float healedUntil;
    private float heat, beamedAt, coolTime = 1f;

    private ParticleSystem look;
    private bool searched;

    private const float ShowTime = 0.3f;    // longer than the time between two uses of the beam
    private const float CoolDelay = 0.4f;

    // The power slot of the beam, or -1
    public int Slot { get; private set; } = -1;
    public float Heat => heatPercent.Value / 100f;      // the player themselves and the server
    public bool IsBeingHealed => healed.Value;

    private void Awake()
    {
        health = GetComponent<Health>();
        powers = GetComponent<PowerController>();
        body = GetComponent<PlayerBody>();
        loadout = GetComponent<PlayerLoadout>();
        tempo = GetComponent<Tempo>();
        health.ServerDamaged += OnDamaged;
    }

    public override void OnDestroy()
    {
        health.ServerDamaged -= OnDamaged;
        if (look != null) Destroy(look.gameObject);
        base.OnDestroy();
    }

    // ---------------- Server ----------------

    // False if there's nothing to heal. amount: for a player of normal size.
    public bool ServerHealSelf(float amount, float seconds)
    {
        if (!IsServer || !health.ServerIsHurt) return false;
        healLeft = amount * transform.lossyScale.y;   // like their health
        healPerSecond = healLeft / Mathf.Max(0.05f, seconds);
        return true;
    }

    // By someone else's beam
    public void ServerHealed(float amount)
    {
        if (!IsServer || health.IsDead) return;
        if (health.ServerIsHurt) healedUntil = Time.time + ShowTime;
        health.ServerHeal(amount);
    }

    // One use of the beam. True if that was too much, and it has to cool down.
    public bool ServerHeatUp(int usesToOverheat, float secondsToCool)
    {
        coolTime = Mathf.Max(0.05f, secondsToCool);
        beamedAt = Time.time;
        heat += 1f / Mathf.Max(1, usesToOverheat);
        if (heat < 0.999f) return false;
        heat = 0f;
        return true;
    }

    private void OnDamaged(DamageInfo info, bool lethal) => healLeft = 0f;

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned) return;
        float dt = Time.fixedDeltaTime * tempo.Pace;

        if (health.IsDead) healLeft = healedUntil = heat = 0f;
        if (healLeft > 0f && dt > 0f)
        {
            float amount = Mathf.Min(healLeft, healPerSecond * dt);
            healLeft = health.ServerIsHurt ? healLeft - amount : 0f;
            health.ServerHeal(amount);
        }
        healed.Value = healLeft > 0f || Time.time < healedUntil;

        if (heat > 0f && Time.time >= beamedAt + CoolDelay) heat = Mathf.Max(0f, heat - dt / coolTime);
        heatPercent.Value = (byte)(Mathf.CeilToInt(heat * 20f) * 5);   // in steps, so it isn't sent all the time
    }

    // ---------------- Every client ----------------

    private void Update()
    {
        if (!IsSpawned || !body.Applied) return;
        if (!searched)
        {
            searched = true;
            for (int slot = 0; slot < 4; slot++)
            {
                Power power = PowerController.PowerAt(slot < 2 ? loadout.leftArm : loadout.rightArm, slot % 2);
                if (power != null && power.effects != null && System.Array.Exists(power.effects, e => e is HealBeamEffect)) Slot = slot;
            }
        }

        // Your own screen gets a colour instead, see GameHUD
        bool show = healed.Value && !(NetworkObject.IsPlayerObject && IsOwner);
        if (show)
        {
            if (look == null) look = Instantiate(healLook);   // not on the player, or a disguise would copy it
            look.transform.position = transform.position;
            look.transform.localScale = Vector3.one * transform.lossyScale.x;
            if (!look.isPlaying) look.Play();
        }
        else if (look != null && look.isPlaying) look.Stop();
    }

    public override void OnNetworkDespawn()
    {
        if (look != null) look.Stop();
    }
}
