using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// A gun shot out of a Gun-Gun, or dropped by someone who had one. The server moves it; it hurts the first one it flies into,
// then lies around until somebody with a Gun-Gun takes it.
[RequireComponent(typeof(SizeModifiable), typeof(Tempo))]
public class FoundGun : NetworkBehaviour
{
    [Tooltip("Has the list of guns")]
    [SerializeField] private GunThrowEffect settings;
    [Tooltip("The gun's model goes in here")]
    [SerializeField] private Transform look;
    [Tooltip("Shown on the ground while it can be picked up")]
    [SerializeField] private GameObject glow;
    [SerializeField] private float lifetime = 25f;
    [Tooltip("Of the sphere that bumps into things")]
    [SerializeField] private float radius = 0.12f;
    [SerializeField, Range(0f, 1f)] private float bounce = 0.35f;

    public static readonly List<FoundGun> All = new();

    private readonly NetworkVariable<byte> gun = new();
    private readonly NetworkVariable<bool> free = new();      // can be picked up
    private readonly NetworkVariable<bool> lying = new();

    private SizeModifiable size;
    private Tempo tempo;

    // Server only
    private PlayerNetwork thrower;
    private ulong throwerId;
    private Vector3 velocity;
    private bool armed;       // still hurts
    private float age, nextGroundCheck;
    private static readonly RaycastHit[] hits = new RaycastHit[16];

    public int Ammo { get; private set; }
    public PlayerNetwork Thrower => thrower;
    public int Index => gun.Value;
    public Power Gun => settings.guns[gun.Value];
    public bool CanTake => IsSpawned && free.Value;
    public float Size => size.Current.Value;
    public bool IsFlying => !lying.Value;

    private void Awake()
    {
        size = GetComponent<SizeModifiable>();
        tempo = GetComponent<Tempo>();
        glow.SetActive(false);
    }

    // ---------------- Server ----------------

    // hurts: shot at people, instead of just dropped
    public static FoundGun ServerSpawn(GunThrowEffect settings, int index, int ammo, float size, PlayerNetwork by, Vector3 from, Vector3 velocity, bool hurts)
    {
        FoundGun g = Instantiate(settings.prefab, from, Quaternion.LookRotation(velocity.sqrMagnitude > 0.01f ? velocity : Vector3.forward));
        g.gun.Value = (byte)index;
        g.free.Value = !hurts && ammo > 0;
        g.Ammo = ammo;
        g.thrower = by;
        g.throwerId = by.OwnerClientId;
        g.velocity = velocity;
        g.armed = hurts;
        g.GetComponent<SizeModifiable>().ServerStartAt(size);
        if (ammo <= 0) g.lifetime = 1.5f;
        g.NetworkObject.Spawn();
        return g;
    }

    // A magnet pulls it along
    public void ServerBendTowards(Vector3 point, float acceleration)
    {
        if (!IsServer || tempo.Stopped) return;
        Vector3 to = point - transform.position;
        if (to.magnitude < 1.5f) return;
        if (lying.Value)
        {
            lying.Value = false;
            transform.position += Vector3.up * (radius * size.Shown + 0.02f);   // clear of the floor, or it would be stuck to it
        }
        velocity = Vector3.MoveTowards(velocity, to.normalized * 12f, acceleration * tempo.Pace * Time.fixedDeltaTime);
    }

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned || tempo.Stopped) return;
        float dt = Time.fixedDeltaTime * tempo.Pace;
        age += dt;
        if (age >= lifetime || transform.position.y < -40f) { NetworkObject.Despawn(); return; }

        if (lying.Value)
        {
            // The building it lies on can go away, and it can grow
            if (Time.time < nextGroundCheck) return;
            nextGroundCheck = Time.time + 0.2f;
            if (!LieDown()) lying.Value = false;
            return;
        }

        velocity += Physics.gravity * dt;
        Vector3 step = velocity * dt;
        float distance = step.magnitude;
        if (distance <= 0f) return;

        if (!TryGetHit(step / distance, distance, out RaycastHit hit))
        {
            transform.position += step;
            transform.Rotate(velocity.magnitude * 45f * dt, 0f, 0f);   // end over end
            return;
        }

        Vector3 normal = hit.distance > 0f ? hit.normal : -step / distance;   // already touching: no real normal
        transform.position += step / distance * Mathf.Max(0f, hit.distance - 0.01f);
        bool person = hit.collider.GetComponentInParent<IDamageable>() != null;
        if (person && armed) Hurt(hit, step / distance);
        SetHarmless();

        velocity = Vector3.Reflect(velocity, normal) * (person ? 0.2f : bounce);
        if (!person && normal.y > 0.6f && velocity.magnitude < 2.5f && LieDown())
        {
            velocity = Vector3.zero;
            lying.Value = true;
        }
    }

    private void SetHarmless()
    {
        if (!armed) return;
        armed = false;
        free.Value = Ammo > 0;
    }

    private void Hurt(RaycastHit hit, Vector3 way)
    {
        var ctx = new PowerContext
        {
            net = thrower,
            ownerClientId = throwerId,
            shot = true,
            origin = transform.position,
            point = hit.distance > 0f ? hit.point : transform.position,
            from = transform.position - way * 3f,
            aim = way,
            size = Size
        };
        ctx.targets.Add(hit.collider.gameObject);
        settings.damage.ServerApply(ctx);
    }

    // Flat on its side on the floor below it. False if there is none.
    private bool LieDown()
    {
        float reach = (radius + 0.25f) * size.Shown;
        if (!PlaceObjectEffect.TryHit(transform.position + Vector3.up * 0.1f, Vector3.down, reach + 0.1f, out RaycastHit ground)) return false;
        Vector3 along = Vector3.ProjectOnPlane(transform.forward, ground.normal);
        if (along.sqrMagnitude < 0.01f) along = Vector3.ProjectOnPlane(transform.up, ground.normal);
        if (!lying.Value) transform.rotation = Quaternion.LookRotation(along, ground.normal) * Quaternion.Euler(0f, 0f, 90f);
        transform.position = ground.point + ground.normal * (0.04f * size.Shown);
        return true;
    }

    private bool TryGetHit(Vector3 way, float distance, out RaycastHit best)
    {
        best = default;
        bool found = false;
        int count = Physics.SphereCastNonAlloc(transform.position, radius * size.Shown, way, hits, distance, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Collider c = hits[i].collider;
            if (found && hits[i].distance >= best.distance) continue;
            if (c.GetComponentInParent<Projectile>() != null) continue;
            // Not the one who shot it, and once it's harmless it doesn't get in anyone's way
            var player = c.GetComponentInParent<Movement>();
            if (player != null && (!armed || (thrower != null && player.gameObject == thrower.gameObject))) continue;
            if (thrower != null && StretchFist.IsOwn(c, thrower)) continue;
            if (c.TryGetComponent(out BubbleDome dome) && !dome.Blocks(transform.position, way)) continue;   // flying out
            best = hits[i];
            found = true;
        }
        return found;
    }

    // ---------------- Everyone ----------------

    // The one somebody would pick up, or null. Also used by the HUD.
    public static FoundGun Find(Vector3 eye, Vector3 aim, float playerSize, float reach)
    {
        reach *= Mathf.Max(1f, playerSize);
        FoundGun best = null;
        float bestScore = float.MaxValue;
        foreach (FoundGun g in All)
        {
            if (!g.CanTake) continue;
            Vector3 to = g.transform.position + Vector3.up * 0.1f - eye;
            float angle = Vector3.Angle(to, aim);
            bool atFeet = new Vector2(to.x, to.z).magnitude < 0.9f * Mathf.Max(1f, playerSize);
            if (to.magnitude > reach || (angle > 40f && !atFeet)) continue;
            float score = angle + to.magnitude * 5f;
            if (score >= bestScore || PlaceObjectEffect.TryHit(eye, to.normalized, to.magnitude - 0.1f, out _)) continue;
            best = g;
            bestScore = score;
        }
        return best;
    }

    public override void OnNetworkSpawn()
    {
        All.Add(this);

        GunView model = Instantiate(Gun.gunPrefab, look);
        model.HideFlash();
        model.transform.localPosition = new Vector3(0f, -0.06f, -0.08f);   // turns around its middle instead of the grip
    }

    public override void OnNetworkDespawn() => All.Remove(this);

    private void Update()
    {
        if (!IsSpawned) return;
        bool show = lying.Value && free.Value;
        if (glow.activeSelf != show) glow.SetActive(show);
        if (show) glow.transform.rotation = Quaternion.LookRotation(Vector3.down);
    }
}
