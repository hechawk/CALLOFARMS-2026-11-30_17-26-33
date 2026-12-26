using Unity.Netcode;
using UnityEngine;

// The Spraycan: how full the can is, and how much paint is on this player. The server decides, every client shows it.
// Every player has it, because anyone can get painted. What the painted player sees themselves is in PaintView.
[DefaultExecutionOrder(1000)]   // after the animations have moved the body
public class PlayerPaint : NetworkBehaviour
{
    [Tooltip("What comes out of the can. Set it to loop and not play by itself; it points along Z.")]
    [SerializeField] private ParticleSystem mist;
    [Tooltip("When a thrown can bursts")]
    [SerializeField] private ParticleSystem burst;
    [Tooltip("Splats on walls and floors, in different shapes")]
    [SerializeField] private Material[] splats;
    [Tooltip("Over the body of someone who was painted")]
    [SerializeField] private Material coat;
    [Tooltip("The same shapes, for the screen")]
    [SerializeField] private Sprite[] screenSplats;
    [SerializeField] private Sprite screenDrip;

    [Header("Paint on a player")]
    [Tooltip("Seconds it stays after the last bit, before it goes away")]
    [SerializeField] private float stayTime = 3f;
    [Tooltip("Seconds it takes to go away, with the most there can be")]
    [SerializeField] private float fadeTime = 2f;

    [Header("One for each player, without teams")]
    [SerializeField] private Color[] colors =
    {
        new(1f, 0.2f, 0.65f), new(0.25f, 0.9f, 0.2f), new(1f, 0.6f, 0.05f), new(0.1f, 0.75f, 1f),
        new(0.65f, 0.3f, 1f), new(1f, 0.9f, 0.1f), new(0.1f, 0.9f, 0.7f), new(1f, 0.3f, 0.2f)
    };

    // The most of the screen that can be covered, about
    public const float Most = 0.7f;

    private readonly NetworkVariable<bool> spraying = new();
    private readonly NetworkVariable<byte> usedPercent = new();
    private readonly NetworkVariable<byte> paintPercent = new();
    private readonly NetworkVariable<Color32> paintColor = new();

    private PlayerNetwork net;
    private PlayerBody body;
    private PlayerLoadout loadout;
    private PlayerTeam team;
    private PowerBeams beams;
    private PlayerHeldItems items;
    private PowerController powers;
    private Movement movement;
    private Health health;
    private PlayerDisguise disguise;
    private PlayerShield shield;
    private Tempo tempo;

    // Server only
    private float used, refillTime = 1f, sprayedAt = -10f, markedAt;
    private float paint, paintedAt;

    // Every client
    private SpraycanEffect settings;
    private bool searched;
    private ParticleSystem shownMist;
    private float nextSplat;
    private SeeThroughCopy look;
    private Material lookMaterial;

    private const float SprayGap = 0.2f;       // longer than the time between two uses
    private const float RefillDelay = 0.4f, MarkGap = 0.3f, SplatGap = 0.07f;
    private static readonly Vector3 Nozzle = new(0f, 0.122f, 0.012f);   // on the held can
    private static readonly int ColorId = Shader.PropertyToID("_Color"), AmountId = Shader.PropertyToID("_Amount");

    // The power slot of spraying, or -1
    public int Slot { get; private set; } = -1;
    public float Worn => usedPercent.Value / 100f;                 // how empty the can is
    public float Painted => paintPercent.Value / 100f;             // about how much of their screen is covered
    public Color PaintedWith => paintColor.Value;
    public bool IsSpraying => spraying.Value;
    public Sprite[] ScreenSplats => screenSplats;
    public Sprite ScreenDrip => screenDrip;

    // Their own paint: the colour of their team, or one of their own
    public Color Color => team.FightsFor != 0 ? Teams.ColorOf(team.FightsFor) : colors[(int)(OwnerClientId % (ulong)colors.Length)];

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        body = GetComponent<PlayerBody>();
        loadout = GetComponent<PlayerLoadout>();
        team = GetComponent<PlayerTeam>();
        beams = GetComponent<PowerBeams>();
        items = GetComponent<PlayerHeldItems>();
        powers = GetComponent<PowerController>();
        movement = GetComponent<Movement>();
        health = GetComponent<Health>();
        disguise = GetComponent<PlayerDisguise>();
        shield = GetComponent<PlayerShield>();
        tempo = GetComponent<Tempo>();
    }

    public override void OnDestroy()
    {
        if (shownMist != null) Destroy(shownMist.gameObject);
        look?.Destroy();
        if (lookMaterial != null) Destroy(lookMaterial);
        base.OnDestroy();
    }

    public override void OnNetworkDespawn()
    {
        if (shownMist != null) shownMist.Stop();
        ShowCoat(false);
    }

    // ---------------- Server ----------------

    // One use of the can. True if that was the last of it.
    public bool ServerSpray(int usesInCan, float secondsToRefill)
    {
        refillTime = Mathf.Max(0.05f, secondsToRefill);
        sprayedAt = Time.time;
        spraying.Value = true;
        used += 1f / Mathf.Max(1, usesInCan);
        if (used < 0.999f) return false;
        used = 0f;
        spraying.Value = false;
        return true;
    }

    // Paint from another player. False if something was in the way of it.
    public bool ServerPaint(PlayerPaint by, float amount, Vector3 from)
    {
        if (!IsServer || amount <= 0f || health.IsDead || movement.Transformed || health.ServerProtected) return false;
        if (PlayerTeam.Allied(by, this) || DuelArena.Separates(by.transform.position, transform.position)) return false;
        if (disguise.IsObject) return false;   // a hit marker would give them away
        if (shield.ServerAbsorb(from, 0f)) return false;
        paint = Mathf.Min(Most, paint + amount);
        paintedAt = Time.time;
        paintColor.Value = by.Color;
        return true;
    }

    // Not for every bit of a spray
    public void ServerMarkHit(Vector3 point)
    {
        if (Time.time < markedAt + MarkGap) return;
        markedAt = Time.time;
        net.BroadcastEvent(PlayerEvent.Hit, point);
    }

    public void ServerShowBurst(Vector3 point, float radius) => BurstRpc(point, radius, Color);

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned) return;
        float dt = Time.fixedDeltaTime * tempo.Pace;

        if (spraying.Value && (Time.time >= sprayedAt + SprayGap || health.IsDead || tempo.Stopped)) spraying.Value = false;
        if (used > 0f && Time.time >= sprayedAt + RefillDelay) used = Mathf.Max(0f, used - dt / refillTime);
        usedPercent.Value = Steps(used);

        if (health.IsDead) paint = 0f;
        else if (paint > 0f && Time.time >= paintedAt + stayTime) paint = Mathf.Max(0f, paint - Most * Time.fixedDeltaTime / fadeTime);
        paintPercent.Value = Steps(paint);
    }

    // So it isn't sent all the time
    private static byte Steps(float part) => (byte)(Mathf.CeilToInt(part * 25f - 0.001f) * 4);

    // ---------------- Every client ----------------

    private void LateUpdate()
    {
        if (!IsSpawned || !body.Applied) return;
        if (!searched) FindCan();
        if (settings != null) ShowSpray();

        // Your own is on your screen instead, see PaintView
        ShowCoat(paintPercent.Value > 0 && !health.IsDead && !disguise.IsOn && !movement.Transformed && !(NetworkObject.IsPlayerObject && IsOwner));
        if (look == null) return;
        lookMaterial.SetColor(ColorId, PaintedWith);
        lookMaterial.SetFloat(AmountId, Painted / Most);
        look.Follow();
    }

    private void FindCan()
    {
        searched = true;
        for (int slot = 0; slot < 4; slot++)
        {
            Power power = PowerController.PowerAt(slot < 2 ? loadout.leftArm : loadout.rightArm, slot % 2);
            if (power == null || power.effects == null) continue;
            foreach (PowerEffect effect in power.effects)
                if (effect is SpraycanEffect can) { settings = can; Slot = slot; return; }
        }
    }

    private void ShowSpray()
    {
        if (!spraying.Value)
        {
            if (shownMist != null && shownMist.isEmitting) shownMist.Stop();
            return;
        }

        float size = transform.lossyScale.x, range = settings.range * size;
        Vector3 eye = powers.EyePosition, aim = Quaternion.Euler(net.Pitch.Value, transform.eulerAngles.y, 0f) * Vector3.forward;
        if (shownMist == null)
        {
            shownMist = Instantiate(mist);   // not on the player, or a disguise would copy it
            ParticleSystem.MainModule main = shownMist.main;
            main.startColor = Color;
        }
        HeldItem can = items.Item(Slot / 2, beams.SeesViewmodel);
        Vector3 nozzle = can != null ? beams.InView(can.transform.TransformPoint(Nozzle)) : beams.HandPosition(Slot / 2);
        shownMist.transform.SetPositionAndRotation(nozzle, Quaternion.LookRotation(eye + aim * range - nozzle));
        shownMist.transform.localScale = Vector3.one * size;
        if (!shownMist.isEmitting) shownMist.Play();

        if (Time.time < nextSplat) return;
        nextSplat = Time.time + SplatGap;
        Vector2 off = Random.insideUnitCircle * Mathf.Tan(settings.angle * 0.6f * Mathf.Deg2Rad);
        Vector3 way = (aim + Quaternion.LookRotation(aim) * new Vector3(off.x, off.y, 0f)).normalized;
        if (PlaceObjectEffect.TryHit(eye, way, range, out RaycastHit hit))
            PaintSplats.Add(splats, hit, Color, Random.Range(0.25f, 0.5f) * size * Mathf.Lerp(0.6f, 1.5f, hit.distance / range));
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void BurstRpc(Vector3 point, float radius, Color32 color)
    {
        ParticleSystem drops = Instantiate(burst, point, Quaternion.identity);
        ParticleSystem.MainModule main = drops.main;
        main.startColor = (Color)color;
        drops.transform.localScale = Vector3.one * (radius / 5f);
        drops.Play();

        PaintAround(point, Vector3.down, radius, color, 0.4f);   // a big one right where it landed
        const int Ways = 26;
        for (int i = 0; i < Ways; i++)
        {
            // Evenly over a ball, then a bit off
            float up = 1f - 2f * (i + 0.5f) / Ways, round = i * 2.39996f, flat = Mathf.Sqrt(1f - up * up);
            PaintAround(point, new Vector3(Mathf.Cos(round) * flat, up, Mathf.Sin(round) * flat) + Random.insideUnitSphere * 0.25f, radius, color, 0.2f);
        }
    }

    private void PaintAround(Vector3 point, Vector3 way, float radius, Color color, float part)
    {
        if (PlaceObjectEffect.TryHit(point, way.normalized, radius, out RaycastHit hit))
            PaintSplats.Add(splats, hit, color, radius * part * Random.Range(0.8f, 1.4f));
    }

    private void ShowCoat(bool show)
    {
        if (show == (look != null)) return;
        look?.Destroy();
        look = null;
        if (!show) return;
        if (lookMaterial == null) lookMaterial = new Material(coat);
        look = new SeeThroughCopy(gameObject, lookMaterial);
    }
}
