using Unity.Netcode;
using UnityEngine;

// A bubble from the Bubble Gun. The server flies it until it catches someone, then carries them up until it pops.
// Its collider is on the Ignore Raycast layer: shots hit it, but it doesn't count as a wall and players walk through it.
[DefaultExecutionOrder(1000)]
public class Bubble : NetworkBehaviour, IDamageable, ISizeChangeable
{
    [SerializeField] private Transform look;
    [SerializeField] private SphereCollider shell;
    [SerializeField] private ParticleSystem popLook;

    private readonly NetworkVariable<float> radius = new(0.5f);
    private readonly NetworkVariable<NetworkObjectReference> inside = new();

    // Server only
    private BubbleTrapEffect settings;
    private PlayerNetwork owner;
    private Vector3 direction;
    private float speed, age;
    private float size, normalRadius;
    private Movement caught;
    private Health caughtHealth;
    private bool popped;

    private Tempo tempo;
    private float shown = 0.1f;

    private void Awake() => tempo = GetComponent<Tempo>();

    private const float WallRadius = 0.25f;   // smaller than it looks, so it doesn't pop on the floor it floats over
    private const float RoomInside = 1.35f;   // smallest radius a normal sized player fits in
    private static readonly RaycastHit[] hits = new RaycastHit[16];
    private static readonly Collider[] near = new Collider[16];

    // ---------------- Server ----------------

    public void ServerLaunch(BubbleTrapEffect effect, PowerContext ctx)
    {
        settings = effect;
        owner = ctx.net;
        direction = ctx.aim.normalized;
        speed = Mathf.Lerp(effect.smallSpeed, effect.bigSpeed, ctx.charge);
        normalRadius = Mathf.Lerp(effect.smallRadius, effect.bigRadius, ctx.charge);
        size = ctx.UserSize;
        radius.Value = normalRadius * size;
        NetworkObject.SpawnWithOwnership(ctx.ownerClientId);   // so it goes away if the player leaves
    }

    public bool ServerTakeDamage(in DamageInfo info)
    {
        if (!IsServer || popped) return false;
        ServerPop();
        return true;
    }

    // Shrinking it until the person inside doesn't fit any more pops it
    public void ServerChangeScale(in SizeInfo info)
    {
        if (!IsServer || popped) return;
        size = info.Apply(size);
        radius.Value = normalRadius * size;
        if (caught != null && radius.Value < RoomInside * 0.8f * caught.transform.lossyScale.y) ServerPop();
    }

    public void ServerPop()
    {
        if (popped || !IsSpawned) return;
        popped = true;
        NetworkObject.Despawn();
    }

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned || popped || tempo.Stopped) return;
        float dt = Time.fixedDeltaTime * tempo.Pace;
        age += dt;

        if (caughtHealth is not null)
        {
            if (caughtHealth == null || caughtHealth.IsDead || age >= settings.trapTime) ServerPop();
            else transform.position = caught.transform.position;
            return;
        }

        float step = speed * dt;
        if (age >= settings.flyTime || HitsWall(step)) { ServerPop(); return; }
        transform.position += direction * step;
        TryCatch();
    }

    private bool HitsWall(float distance)
    {
        int count = Physics.SphereCastNonAlloc(transform.position, WallRadius, direction, hits, distance, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Collider c = hits[i].collider;
            if (c == shell || c.GetComponentInParent<Movement>() != null || c.GetComponentInParent<Projectile>() != null) continue;
            if (c.TryGetComponent(out BubbleDome dome) && !dome.Blocks(transform.position, direction)) continue;
            return true;
        }
        return false;
    }

    private void TryCatch()
    {
        int players = 1 << owner.gameObject.layer, scenery = ~(players | (1 << 2));
        int count = Physics.OverlapSphereNonAlloc(transform.position, radius.Value, near, players, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            if (!near[i].TryGetComponent(out Movement player) || player.gameObject == owner.gameObject || PlayerTeam.Allied(player, owner) || !player.CanAct) continue;
            if (Physics.Linecast(transform.position, player.transform.position, scenery, QueryTriggerInteraction.Ignore)) continue;   // behind a wall

            if (player.TryGetComponent(out PlayerShield shield) && shield.ServerAbsorb(transform.position - direction * 3f, 0f)) { ServerPop(); return; }
            Catch(player);
            return;
        }
    }

    private void Catch(Movement player)
    {
        caught = player;
        caughtHealth = player.GetComponent<Health>();
        caughtHealth.ServerBubble = this;
        caught.ServerSetFloating(settings.riseSpeed);
        inside.Value = player.GetComponent<NetworkObject>();
        radius.Value = Mathf.Max(radius.Value, RoomInside * player.transform.lossyScale.y);
        normalRadius = radius.Value / size;
        transform.position = player.transform.position;
        age = 0f;
        owner.BroadcastEvent(PlayerEvent.Hit, transform.position);   // hit marker
    }

    // ---------------- Every client ----------------

    public override void OnNetworkSpawn()
    {
        look.localScale = Vector3.one * (shown * 2f);
        shell.radius = radius.Value;
    }

    private void LateUpdate()
    {
        if (!IsSpawned) return;
        shell.radius = radius.Value;
        shown = Mathf.Lerp(shown, radius.Value, 1f - Mathf.Exp(-12f * Time.deltaTime));
        look.localScale = Vector3.one * (shown * 2f);

        // Exactly around the player, instead of trailing behind over the network
        if (inside.Value.TryGet(out NetworkObject player)) look.position = player.transform.position;
        else look.localPosition = Vector3.zero;
    }

    public override void OnNetworkDespawn()
    {
        if (IsServer && caughtHealth != null)
        {
            caughtHealth.ServerBubble = null;
            caught.ServerSetFloating(0f);
        }
        Pop(popLook, look.position, shown);
    }

    // Droplets flying off, on this client only. Not when the match closes.
    public static void Pop(ParticleSystem prefab, Vector3 position, float size)
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || manager.ShutdownInProgress || MatchManager.Instance == null || MatchManager.Instance.State.Value != MatchState.Running) return;
        ParticleSystem drops = Instantiate(prefab, position, Quaternion.identity);
        ParticleSystem.ShapeModule shape = drops.shape;
        shape.radius = size;
        drops.Play();
    }
}
