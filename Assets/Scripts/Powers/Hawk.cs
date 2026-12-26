using Unity.Netcode;
using UnityEngine;

// The Hawkins hawk while it's out. The server flies it, looks for enemies and claws them; every client flaps its wings.
// It circles over a spot and marks enemies for its owner and their allies. On command it dives at them, again and again.
public class Hawk : NetworkBehaviour, IDamageable, ISizeChangeable, ICopyable
{
    private enum State : byte { Circling, Climbing, Diving, Returning }

    [SerializeField] private Transform model;
    [SerializeField] private ParticleSystem debris;

    [Header("Moving parts, left and right")]
    [SerializeField] private Transform head;
    [SerializeField] private Transform[] wings;
    [SerializeField] private Transform[] tips;
    [Tooltip("The band on its tail is red for everyone but the owner")]
    [SerializeField] private Renderer band;
    [SerializeField] private int bandMaterial;
    [SerializeField] private Color enemyBand = Color.red;

    private readonly NetworkVariable<float> size = new(1f);
    private readonly NetworkVariable<State> state = new();

    // Server only
    private HawkSpotEffect settings;
    private PlayerHawk player;
    private PlayerNetwork owner;
    private Health ownerHealth;
    private Vector3 centre;                     // of its circles, on the ground
    private Vector3 direction;
    private Movement target;
    private float age, stateTime, nextLook;
    private bool alone;                         // a copy: it attacks by itself and has no hand to go back to
    private int turning;                        // which way round it circles

    // 0 = dead, 1 = full
    public float Strength { get; private set; } = 1f;

    private Tempo tempo;

    private const float LookInterval = 0.35f;
    private const float Radius = 0.3f;          // of its body, for not flying into walls
    private const float LongestDive = 3f, LongestClimb = 2.5f, ClimbHeight = 6f, DiveFrom = 6f;
    private const float LongestReturn = 4f;     // then it flies through walls
    private static readonly float[] Ways = { 30f, -30f, 60f, -60f, 100f, -100f };
    private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

    private void Awake() => tempo = GetComponent<Tempo>();

    // ---------------- Server ----------------

    // Before spawning it
    public void ServerSetUp(PlayerHawk hawkOwner, float startSize, Vector3 spot) => SetUp(hawkOwner, hawkOwner.Settings, startSize, spot);

    private void SetUp(PlayerHawk hawkOwner, HawkSpotEffect effect, float startSize, Vector3 spot)
    {
        player = hawkOwner;
        settings = effect;
        owner = hawkOwner.GetComponent<PlayerNetwork>();
        ownerHealth = hawkOwner.GetComponent<Health>();
        size.Value = startSize;
        centre = Ground(spot);
        direction = (transform.forward + Vector3.up).normalized;
        turning = Random.value < 0.5f ? -1 : 1;
    }

    public string CopyName => "hawk";

    public CopyRecipe ServerCopy()
    {
        HawkSpotEffect effect = settings;
        NetworkObject prefab = Copies.PrefabOf(NetworkObject);
        float was = size.Value;
        return (by, ground, facing) => Copies.Spawn(prefab, by, ground + Vector3.up * 1.2f, facing, o =>
        {
            var copy = o.GetComponent<Hawk>();
            copy.SetUp(by.GetComponent<PlayerHawk>(), effect, was, ground);
            copy.alone = true;
        });
    }

    // False if it was already on its way
    public bool ServerCallBack()
    {
        if (state.Value == State.Returning) return false;
        Enter(State.Returning);
        return true;
    }

    // The enemy closest to where its owner looks from there, otherwise the one closest to it. False if there's nobody.
    public bool ServerAttack(Vector3 from, Vector3 aim)
    {
        if (state.Value == State.Returning) return false;
        Movement found = PickTarget(owner, settings, transform.position, from, aim);
        if (found == null) return false;
        target = found;
        Enter(State.Climbing);
        ScreechRpc();
        return true;
    }

    // Its owner and their allies can't hurt it
    public bool ServerTakeDamage(in DamageInfo info)
    {
        if (!IsServer || !IsSpawned || info.amount <= 0 || info.attackerClientId == OwnerClientId || PlayerTeam.IsFriendly(info.attackerClientId, owner)) return false;
        Strength -= info.amount / (settings.health * size.Value);
        if (Strength <= 0f) NetworkObject.Despawn();
        return true;
    }

    public void ServerChangeScale(in SizeInfo info)
    {
        if (IsServer && IsSpawned) size.Value = info.Apply(size.Value);
    }

    private void Enter(State next)
    {
        state.Value = next;
        stateTime = 0f;
    }

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned || tempo.Stopped) return;
        float step = Time.fixedDeltaTime * tempo.Pace;
        age += step;
        stateTime += step;

        if (age >= nextLook)
        {
            nextLook = age + LookInterval;
            Spot();
            if (alone && state.Value == State.Circling) ServerAttack(transform.position, Vector3.zero);
        }
        if (!alone && state.Value != State.Returning && (ownerHealth.IsDead || (age >= settings.flightTime && state.Value != State.Diving))) Enter(State.Returning);

        switch (state.Value)
        {
            case State.Circling: Circle(step); break;
            case State.Climbing: Climb(step); break;
            case State.Diving: Dive(step); break;
            case State.Returning: Return(step); break;
        }
        if (IsSpawned && transform.position.y < -40f) NetworkObject.Despawn();
    }

    private void Spot()
    {
        PlayerSpotter[] viewers = null;
        foreach (Movement other in FindObjectsByType<Movement>())
        {
            if (!IsEnemy(other, owner) || Vector3.Distance(transform.position, other.transform.position) > settings.spotRange || !Sees(transform.position, other)) continue;
            viewers ??= FindObjectsByType<PlayerSpotter>();
            foreach (PlayerSpotter viewer in viewers)
                if (viewer.gameObject == owner.gameObject || PlayerTeam.Allied(owner, viewer)) viewer.ServerShowSpotted(other.GetComponent<NetworkObject>(), settings.markedFor);
        }
    }

    private void Circle(float step)
    {
        Vector3 outwards = Flat(transform.position - centre);
        if (outwards.sqrMagnitude < 0.01f) outwards = Flat(transform.forward);
        Vector3 ahead = Quaternion.Euler(0f, 40f * turning, 0f) * outwards.normalized * settings.circleRadius;
        Vector3 goal = centre + ahead;
        goal.y = Below(goal, settings.height);
        Fly(goal, settings.speed, settings.turnSpeed, step);
    }

    // Up and away from its target, then back around until it has them in front of it
    private void Climb(float step)
    {
        if (!Aims()) { Enter(State.Circling); return; }
        Vector3 at = target.transform.position, away = Flat(transform.position - at);
        bool far = away.magnitude > DiveFrom, tooLong = stateTime > LongestClimb;   // there isn't room for it everywhere

        float angle = Vector3.Angle(direction, at - transform.position);
        if (stateTime > 0.5f && ((far && angle < 50f) || (tooLong && angle < 100f)) && Sees(transform.position, target)) { Enter(State.Diving); return; }
        if (stateTime > LongestClimb * 2f) { target = null; return; }              // can't get to them

        Vector3 goal = far || stateTime < 0.1f ? at : at + (away.magnitude > 1f ? away : Flat(direction)).normalized * (DiveFrom + 4f);
        goal.y = Below(goal, ClimbHeight + at.y - centre.y);
        Fly(goal, settings.speed, settings.turnSpeed * 1.5f, step);
    }

    private void Dive(float step)
    {
        if (!Aims()) { Enter(State.Circling); return; }
        Vector3 chest = target.transform.position + Vector3.up * (0.35f * target.transform.lossyScale.y);
        float reach = settings.clawReach * size.Value + 0.5f * target.transform.lossyScale.x;
        if (Vector3.Distance(transform.position, chest) <= reach)
        {
            bool hurt = target.GetComponent<Health>().ServerTakeDamage(new DamageInfo
            {
                amount = Mathf.Max(1, Mathf.RoundToInt(settings.damage * size.Value)),
                attackerClientId = OwnerClientId,
                hitPoint = chest,
                from = transform.position
            });
            if (hurt) owner.BroadcastEvent(PlayerEvent.Hit, chest);
            ClawRpc();
            direction = (Flat(direction).normalized + Vector3.up).normalized;
            Enter(State.Climbing);
            return;
        }
        // Past them or taking too long: another try
        if (stateTime > LongestDive || (stateTime > 0.4f && Vector3.Dot(chest - transform.position, direction) < 0f)) { Enter(State.Climbing); return; }
        Fly(chest, settings.diveSpeed, settings.turnSpeed * 1.5f, step);
    }

    // Goes on with someone else when its target is gone. False if there's nobody left.
    private bool Aims()
    {
        if (target != null && IsEnemy(target, owner) && Vector3.Distance(transform.position, target.transform.position) <= settings.attackRange) { centre = Ground(target.transform.position); return true; }
        target = PickTarget(owner, settings, transform.position, transform.position, Vector3.zero);
        if (target != null && state.Value == State.Diving) Enter(State.Climbing);
        return target != null;
    }

    private void Return(float step)
    {
        if (ownerHealth.IsDead) { Land(); return; }

        Vector3 hand = player.HandPosition;
        float left = Vector3.Distance(transform.position, hand);
        if (left < 1.2f + 0.3f * size.Value) { Land(); return; }

        if (stateTime < LongestReturn) { Fly(hand + Vector3.up * Mathf.Min(1.5f, left * 0.15f), settings.speed * 1.4f, settings.turnSpeed * 2f, step); return; }
        direction = (hand - transform.position).normalized;
        transform.SetPositionAndRotation(Vector3.MoveTowards(transform.position, hand, (18f + 25f * (stateTime - LongestReturn)) * step), Quaternion.LookRotation(direction));
    }

    private void Land()
    {
        player.ServerCameHome();
        NetworkObject.Despawn();
    }

    // ---------------- Flying ----------------

    // Turns towards the goal and goes forwards, around whatever is in the way
    private void Fly(Vector3 goal, float speed, float turnSpeed, float step)
    {
        Vector3 to = goal - transform.position, want = to.normalized;
        if (want == Vector3.zero) want = direction;
        float look = Mathf.Min(speed * 0.35f + Radius, to.magnitude);
        if (IsBlocked(want, look)) want = WayAround(want, look);

        direction = Vector3.RotateTowards(direction, want, turnSpeed * Mathf.Deg2Rad * step, 0f).normalized;
        float distance = speed * step, body = Radius * Mathf.Min(1f, size.Value);
        if (PlaceObjectEffect.TryHit(transform.position, direction, distance + body, out RaycastHit hit))
        {
            // Along the wall instead of into it
            direction = (Vector3.ProjectOnPlane(direction, hit.normal).normalized + hit.normal * 0.3f).normalized;
            distance = IsBlocked(direction, distance + body) ? 0f : distance;
        }
        transform.position += direction * distance;
        transform.rotation = Quaternion.LookRotation(Mathf.Abs(direction.y) > 0.98f ? direction + transform.forward * 0.2f : direction);
    }

    private bool IsBlocked(Vector3 way, float distance) => PlaceObjectEffect.TryHit(transform.position, way, distance, out _);

    // Rather over things than beside them
    private Vector3 WayAround(Vector3 want, float look)
    {
        Vector3 flat = Flat(want).sqrMagnitude > 0.01f ? Flat(want).normalized : Flat(transform.forward).normalized;
        Vector3 over = (flat + Vector3.up * 1.2f).normalized;
        if (!IsBlocked(over, look)) return over;
        foreach (float angle in Ways)
        {
            Vector3 way = Quaternion.Euler(0f, angle, 0f) * flat;
            if (!IsBlocked(way, look)) return way;
        }
        return IsBlocked(Vector3.up, look) ? -flat : Vector3.up;
    }

    private static Vector3 Ground(Vector3 below) => PlaceObjectEffect.TryHit(below + Vector3.up * 0.1f, Vector3.down, 60f, out RaycastHit hit) ? hit.point : below;

    // How high it can be there: that far above the ground, but under the ceiling
    private float Below(Vector3 at, float height)
    {
        Vector3 from = new(at.x, centre.y + 0.5f, at.z);
        return PlaceObjectEffect.TryHit(from, Vector3.up, height, out RaycastHit ceiling) ? Mathf.Max(from.y, ceiling.point.y - 1f) : from.y + height - 0.5f;
    }

    // ---------------- Enemies ----------------

    private static bool IsEnemy(Movement other, PlayerNetwork owner) =>
        other.gameObject != owner.gameObject && !PlayerTeam.Allied(other, owner) && !other.Transformed && !other.GetComponent<Health>().IsDead && !PlayerDisguise.Fools(other, owner) &&
        !DuelArena.Separates(owner.transform.position, other.transform.position);

    private static bool Sees(Vector3 from, Movement other)
    {
        Vector3 middle = other.transform.position - from, top = middle + Vector3.up * (0.7f * other.transform.lossyScale.y);
        return !PlaceObjectEffect.TryHit(from, middle.normalized, middle.magnitude, out _) || !PlaceObjectEffect.TryHit(from, top.normalized, top.magnitude, out _);
    }

    // The one its owner aims at, also behind a wall, because they can be marked. Otherwise the nearest one that can be seen from the hawk.
    public static Movement PickTarget(PlayerNetwork owner, HawkSpotEffect settings, Vector3 hawk, Vector3 eye, Vector3 aim)
    {
        const float aimAngle = 8f;
        Movement aimed = null, nearest = null;
        float bestAngle = aimAngle, closest = float.MaxValue;
        foreach (Movement other in FindObjectsByType<Movement>())
        {
            float distance = Vector3.Distance(hawk, other.transform.position);
            if (distance > settings.attackRange || !IsEnemy(other, owner)) continue;
            float angle = aim == Vector3.zero ? float.MaxValue : Vector3.Angle(aim, other.transform.position - eye);
            if (angle < bestAngle) { bestAngle = angle; aimed = other; }
            if (distance < closest && Sees(hawk, other)) { closest = distance; nearest = other; }
        }
        return aimed != null ? aimed : nearest;
    }

    private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

    // ---------------- Every client ----------------

    private SmoothSize shown;
    private float flapped, flapping = 1f, folded, sinceClaw = 10f, sinceScreech = 10f, lean;
    private Vector3 lastForward;

    public override void OnNetworkSpawn()
    {
        shown.Set(size.Value);
        transform.localScale = Vector3.one * size.Value;
        lastForward = transform.forward;

        if (IsOwner) return;
        var block = new MaterialPropertyBlock();
        block.SetColor(BaseColor, enemyBand);
        band.SetPropertyBlock(block, bandMaterial);
    }

    private void Update()
    {
        if (!IsSpawned) return;
        if (shown.MoveTowards(size.Value)) transform.localScale = Vector3.one * shown.Shown;

        float time = Time.deltaTime * tempo.Pace;
        if (time <= 0f) return;
        sinceClaw += time;
        sinceScreech += time;

        // Glides in circles with a few flaps now and then, flaps when going up, folds its wings in a dive
        bool diving = state.Value == State.Diving;
        bool flaps = !diving && (state.Value != State.Circling || transform.forward.y > 0.12f || Mathf.Repeat(flapped, 60f) < 12f);
        flapping = Mathf.MoveTowards(flapping, flaps ? 1f : 0f, time * 3f);
        folded = Mathf.MoveTowards(folded, diving ? 1f : 0f, time * 5f);
        flapped += time * Mathf.Lerp(5f, 17f, flapping);

        float turn = Vector3.SignedAngle(Flat(lastForward), Flat(transform.forward), Vector3.up) / time;
        lastForward = transform.forward;
        lean = Mathf.Lerp(lean, Mathf.Clamp(-turn * 0.3f, -50f, 50f) * (1f - folded), 1f - Mathf.Exp(-6f * time));

        float beat = Mathf.Sin(flapped) * 38f * flapping, late = Mathf.Sin(flapped - 0.9f) * 30f * flapping, rest = 9f * (1f - flapping) * (1f - folded);
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            wings[i].localRotation = Quaternion.Euler(0f, side * 38f * folded, side * (beat + rest));
            tips[i].localRotation = Quaternion.Euler(0f, side * 48f * folded, side * (late + rest * 0.6f));
        }
        float claw = Mathf.Clamp01(1f - sinceClaw / 0.35f), screech = Mathf.Sin(Mathf.Clamp01(sinceScreech / 0.5f) * Mathf.PI);
        model.localRotation = Quaternion.Euler(-45f * claw, 0f, lean);
        model.localPosition = Vector3.down * (Mathf.Sin(flapped) * 0.03f * flapping);
        head.localRotation = Quaternion.Euler(-35f * screech + 20f * (1f - folded) * (state.Value == State.Circling ? 1f : 0f), 0f, -lean * 0.7f);
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void ClawRpc() => sinceClaw = 0f;

    [Rpc(SendTo.ClientsAndHost)]
    private void ScreechRpc() => sinceScreech = 0f;

    public override void OnNetworkDespawn()
    {
        // Close to its owner's hand it just landed
        if (state.Value == State.Returning) return;
        if (NetworkManager.ShutdownInProgress || MatchManager.Instance == null || MatchManager.Instance.State.Value != MatchState.Running) return;
        foreach (Renderer part in model.GetComponentsInChildren<Renderer>()) Debris.Spawn(debris, part);
    }
}
