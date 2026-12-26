using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

// The Dog Tracker's dog. The server walks it and bites; every client animates it and draws its leash.
// It stays beside its owner until it's let loose, and then hunts enemies until it's whistled back.
[DefaultExecutionOrder(1000)]   // after the camera and animations have moved the hand that holds the leash
public class Dog : NetworkBehaviour, IDamageable, ISizeChangeable, ICopyable
{
    [SerializeField] private Transform model;
    [SerializeField] private ParticleSystem debris;
    [Tooltip("Where it disappears and appears when it couldn't get back by itself")]
    [SerializeField] private GameObject puff;

    [Header("Moving parts")]
    [SerializeField] private Transform head;
    [SerializeField] private Transform jaw;
    [SerializeField] private Transform tail;
    [Tooltip("Front left, front right, back left, back right")]
    [SerializeField] private Transform[] legs;
    [Tooltip("Metres per full step, at size 1")]
    [SerializeField] private float stride = 1.5f;

    [Header("Collar and leash")]
    [SerializeField] private Renderer collar;
    [Tooltip("Which of its materials is the collar. It's red for everyone but the owner.")]
    [SerializeField] private int collarMaterial;
    [SerializeField] private Color enemyCollar = Color.red;
    [SerializeField] private Transform leashEnd;
    [SerializeField] private LineRenderer leash;
    [Tooltip("Metres, at size 1. It's off when the dog is further away.")]
    [SerializeField] private float leashLength = 3.2f;

    private readonly NetworkVariable<float> size = new(1f);
    private readonly NetworkVariable<bool> loose = new();
    private readonly NetworkVariable<NetworkObjectReference> leader = new();

    // Server only
    private DogUnleashEffect settings;
    private PlayerDog player;
    private PlayerNetwork owner;
    private Walker walker;
    private Movement target, unreachable;
    private float ignoreUntil, triedSince;      // for someone it can't get to
    private float nextLook, nextBite, biteAt;
    private float awaySince, reachedAt;         // from its owner
    private bool following;
    private int side;                           // of its owner: 0 = left, 1 = right

    // 0 = dead, 1 = full
    public float Strength { get; private set; } = 1f;

    private Tempo tempo;
    private float clock;            // its own, because time can be slowed or stopped for it

    private const float LookInterval = 0.25f;
    private const float GiveUpTime = 2f, IgnoreTime = 3f;
    private const float Near = 4f;              // this close to its owner it's back
    private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

    private void Awake() => tempo = GetComponent<Tempo>();

    // ---------------- Server ----------------

    // Before spawning it
    public void ServerSetUp(PlayerDog dogOwner, float startSize) => SetUp(dogOwner, dogOwner.Settings, dogOwner.Slot / 2, startSize);

    private void SetUp(PlayerDog dogOwner, DogUnleashEffect effect, int ownerSide, float startSize)
    {
        player = dogOwner;
        settings = effect;
        side = ownerSide;
        owner = dogOwner.GetComponent<PlayerNetwork>();
        leader.Value = dogOwner.NetworkObject;
        size.Value = startSize;
        walker = new Walker(transform);
    }

    public string CopyName => "dog";

    // The copy is always loose, because nobody can whistle it back
    public CopyRecipe ServerCopy()
    {
        DogUnleashEffect effect = settings;
        NetworkObject prefab = Copies.PrefabOf(NetworkObject);
        float was = size.Value;
        return (by, ground, facing) => Copies.Spawn(prefab, by, ground, facing, o =>
        {
            var copy = o.GetComponent<Dog>();
            copy.SetUp(by.GetComponent<PlayerDog>(), effect, 1, was);
            copy.loose.Value = true;
        });
    }

    // False if nothing changes
    public bool ServerSetLoose(bool value)
    {
        if (loose.Value == value) return false;
        loose.Value = value;
        target = unreachable = null;
        biteAt = nextLook = 0f;
        awaySince = reachedAt = clock;
        BarkRpc();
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

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned || tempo.Stopped) return;
        clock += Time.fixedDeltaTime * tempo.Pace;

        if (biteAt > 0f) Bite();
        else if (!loose.Value || !Hunt()) Follow();

        if (transform.position.y < -40f) NetworkObject.Despawn();
    }

    // False if there's nobody to go after
    private bool Hunt()
    {
        if (target != null && !CanHunt(target)) target = null;
        if (clock >= nextLook)
        {
            nextLook = clock + LookInterval;
            Movement nearest = FindEnemy();
            if (nearest != target) { target = nearest; triedSince = clock; }
        }
        if (target == null) return false;

        awaySince = reachedAt = clock;
        if (CanBite(target, 1f))
        {
            triedSince = clock;
            walker.Stand();
            walker.TurnTo(target.transform.position - transform.position, settings.turnSpeed * tempo.Pace);
            if (clock >= nextBite && IsFacing(target))
            {
                biteAt = clock + settings.windUp;
                BiteRpc();
            }
            return true;
        }

        walker.WalkTo(Feet(target), settings.speed * tempo.Pace, settings.turnSpeed * tempo.Pace);
        if (walker.Reaches) triedSince = clock;
        else if (clock - triedSince > GiveUpTime)
        {
            unreachable = target;
            ignoreUntil = clock + IgnoreTime;
            nextLook = 0f;
        }
        return true;
    }

    private void Bite()
    {
        walker.Stand();
        if (target != null) walker.TurnTo(target.transform.position - transform.position, settings.turnSpeed * 0.4f * tempo.Pace);
        if (clock < biteAt) return;

        biteAt = 0f;
        nextBite = clock + settings.biteInterval - settings.windUp;
        if (target == null || !CanHunt(target) || !CanBite(target, 1.15f) || !IsFacing(target)) return;

        bool hurt = target.GetComponent<Health>().ServerTakeDamage(new DamageInfo
        {
            amount = Mathf.Max(1, Mathf.RoundToInt(settings.damage * size.Value)),
            attackerClientId = OwnerClientId,
            hitPoint = target.transform.position,
            from = head.position
        });
        if (hurt && owner != null) owner.BroadcastEvent(PlayerEvent.Hit, target.transform.position);
    }

    // Beside its owner and a bit in front, where they can just see it, on the side of the hand with the leash
    private void Follow()
    {
        if (player == null || player.GetComponent<Health>().IsDead || DuelArena.Separates(transform.position, player.transform.position))
        {
            awaySince = reachedAt = clock;
            walker.Stand();
            return;
        }

        Transform at = player.transform;
        Vector3 spot = Heel(at, side, settings);
        float away = Flat(spot - transform.position).magnitude;
        bool otherFloor = Mathf.Abs(Feet(at).y - transform.position.y) > 1.5f * Mathf.Max(1f, at.lossyScale.y);

        if (away < Near && !otherFloor) awaySince = reachedAt = clock;
        else if (walker.Reaches) reachedAt = clock;
        if ((clock - awaySince > settings.longestReturn || clock - reachedAt > GiveUpTime) && player.CanBeJoined) { JumpBack(); return; }

        if (away > 0.7f || otherFloor) following = true;
        else if (following && (away < 0.15f || walker.Arrived)) following = false;

        if (!following)
        {
            walker.Stand();
            walker.TurnTo(at.forward, settings.turnSpeed * 0.3f * tempo.Pace);
            return;
        }

        // As fast as they walk once it's there, so it doesn't stop and start
        Vector3 theirs = Flat(player.GetComponent<Movement>().HorizontalVelocity);
        float speed = Mathf.Min(settings.returnSpeed, theirs.magnitude + 1f + away * 3f);
        walker.WalkTo(spot + theirs * 0.25f, speed * tempo.Pace, settings.turnSpeed * tempo.Pace);
    }

    // It can't get there, or it takes too long
    private void JumpBack()
    {
        Vector3 from = transform.position, to = SpotBeside(player.transform, side, settings);
        awaySince = reachedAt = clock;
        following = false;
        GetComponent<NetworkTransform>().Teleport(to, Quaternion.Euler(0f, player.transform.eulerAngles.y, 0f), transform.localScale);
        walker = new Walker(transform);   // forgets the floor it stood on, and the way it was going
        JumpedRpc(from, to);
    }

    // Beside someone if there's room and ground, otherwise at their feet
    public static Vector3 SpotBeside(Transform someone, int side, DogUnleashEffect settings)
    {
        Vector3 middle = someone.position, way = Flat(Heel(someone, side, settings) - middle);
        float feet = someone.lossyScale.y;
        if (!PlaceObjectEffect.TryHit(middle, way.normalized, way.magnitude + 0.3f, out _) &&
            PlaceObjectEffect.TryHit(middle + way, Vector3.down, feet + 0.6f, out RaycastHit ground)) return ground.point;
        return PlaceObjectEffect.TryHit(middle, Vector3.down, feet + 0.6f, out ground) ? ground.point : Feet(someone);
    }

    private static Vector3 Heel(Transform someone, int side, DogUnleashEffect settings) =>
        Feet(someone) + (someone.right * (side == 0 ? -1f : 1f) + someone.forward * 0.85f) * (settings.heelDistance * Mathf.Max(0.6f, someone.lossyScale.x));

    private Movement FindEnemy()
    {
        Movement nearest = null;
        float closest = float.MaxValue;
        foreach (Movement other in FindObjectsByType<Movement>())
        {
            if (!CanHunt(other) || (other == unreachable && clock < ignoreUntil)) continue;
            float distance = Vector3.Distance(transform.position, other.transform.position);
            if (other == target) distance -= 2f;   // doesn't keep changing its mind
            if (distance >= closest) continue;
            closest = distance;
            nearest = other;
        }
        return nearest;
    }

    private bool CanHunt(Movement other) =>
        (owner == null || other.gameObject != owner.gameObject) && !PlayerTeam.Allied(other, owner) && !other.Transformed && !other.GetComponent<Health>().IsDead && !PlayerDisguise.Fools(other, owner) &&
        Vector3.Distance(transform.position, other.transform.position) <= settings.huntRange && !DuelArena.Separates(transform.position, other.transform.position);

    private bool CanBite(Movement other, float margin)
    {
        float theirSize = other.transform.lossyScale.y;
        Vector3 to = other.transform.position - transform.position;
        if (Flat(to).magnitude > (settings.biteReach * size.Value + 0.5f * theirSize) * margin) return false;

        // Their feet not much higher than its head (it jumps up a bit), their head no lower than its feet
        if (to.y - theirSize > 1.2f * size.Value || to.y + theirSize < 0f) return false;
        Vector3 from = transform.position + Vector3.up * (0.6f * size.Value), way = other.transform.position - from;
        return !PlaceObjectEffect.TryHit(from, way.normalized, way.magnitude, out _);   // not through walls
    }

    private bool IsFacing(Movement other) => Vector3.Angle(transform.forward, Flat(other.transform.position - transform.position)) < 40f;

    private static Vector3 Feet(Component someone) => someone.transform.position + Vector3.down * someone.transform.lossyScale.y;
    private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

    // ---------------- Every client ----------------

    private SmoothSize shown;
    private float shownClock;
    private float sinceBite = 10f, sinceBark = 10f;
    private float steps, walking, running;
    private Vector3 lastPosition;
    private NetworkObject holder;       // of the leash
    private PowerBeams holderHands;
    private PlayerHeldItems holderItems;
    private PlayerDog holderDog;
    private float leashWidth;

    public override void OnNetworkSpawn()
    {
        shown.Set(size.Value);
        transform.localScale = Vector3.one * size.Value;
        lastPosition = transform.position;
        leashWidth = leash.widthMultiplier;
        leash.enabled = false;

        if (IsOwner) return;
        var block = new MaterialPropertyBlock();
        block.SetColor(BaseColor, enemyCollar);
        collar.SetPropertyBlock(block, collarMaterial);
    }

    private void Update()
    {
        if (!IsSpawned) return;
        if (shown.MoveTowards(size.Value)) transform.localScale = Vector3.one * shown.Shown;
        Animate();
    }

    private void Animate()
    {
        float time = Time.deltaTime * tempo.Pace;
        shownClock += time;
        sinceBite += time;
        sinceBark += time;

        float moved = Flat(transform.position - lastPosition).magnitude;
        lastPosition = transform.position;
        if (moved > 3f) moved = 0f;   // jumped back to its owner
        float speed = Time.deltaTime > 0f ? moved / Time.deltaTime : 0f, ease = 1f - Mathf.Exp(-10f * Time.deltaTime);
        if (!tempo.Stopped)
        {
            walking = Mathf.Lerp(walking, Mathf.Clamp01(speed / 2.5f), ease);
            running = Mathf.Lerp(running, Mathf.InverseLerp(5f, 9f, speed), ease);
        }
        steps += moved / (stride * Mathf.Lerp(1f, 1.5f, running) * shown.Shown) * Mathf.PI * 2f;

        // Walking moves opposite legs together, running moves the front ones and then the back ones
        for (int i = 0; i < legs.Length; i++)
        {
            bool left = i % 2 == 0, front = i < 2;
            float walk = Mathf.Sin(steps + (left == front ? 0f : Mathf.PI)), run = Mathf.Sin(steps + (front ? 0f : 2.4f) + (left ? 0f : 0.45f));
            legs[i].localRotation = Quaternion.Euler(Mathf.Lerp(walk * 30f, run * 48f, running) * walking, 0f, 0f);
        }

        // Barks twice when it's let loose or called. The bite: head back and mouth open, then a jump forwards and shut.
        float bark = Pulse(sinceBark, 0.05f, 0.22f) + Pulse(sinceBark, 0.32f, 0.22f);
        float back = Mathf.Clamp01(sinceBite / 0.15f) * Mathf.Clamp01((0.27f - sinceBite) / 0.08f);
        float forward = Mathf.Clamp01((sinceBite - 0.18f) / 0.06f) * Mathf.Clamp01((0.5f - sinceBite) / 0.2f);
        float pant = Mathf.Sin(shownClock * 14f);
        model.localPosition = new Vector3(0f, Mathf.Abs(Mathf.Cos(steps)) * Mathf.Lerp(0.03f, 0.1f, running) * walking + 0.12f * forward + 0.03f * bark, 0.25f * forward);
        model.localRotation = Quaternion.Euler(Mathf.Sin(steps) * 7f * running - 8f * back - 14f * forward - 5f * bark, 0f, 0f);
        head.localRotation = Quaternion.Euler(-20f * back + 12f * forward - 22f * bark + 4f * Mathf.Sin(steps * 2f) * walking + pant * (1f - walking), Mathf.Sin(shownClock * 0.7f) * 14f * (1f - walking), 0f);
        jaw.localRotation = Quaternion.Euler(32f * Mathf.Clamp01(Mathf.Max(back, bark)) + (6f + 3f * pant) * (1f - forward), 0f, 0f);
        tail.localRotation = Quaternion.Euler(running * 25f, Mathf.Sin(shownClock * 13f) * Mathf.Lerp(28f, 8f, running), 0f);
    }

    private static float Pulse(float time, float start, float length) => Mathf.Sin(Mathf.Clamp01((time - start) / length) * Mathf.PI);

    // From the hand to the collar, hanging down when there's some left
    private void LateUpdate()
    {
        if (!IsSpawned) return;
        if (holder == null && leader.Value.TryGet(out holder))
        {
            holderHands = holder.GetComponent<PowerBeams>();
            holderItems = holder.GetComponent<PlayerHeldItems>();
            holderDog = holder.GetComponent<PlayerDog>();
        }

        bool show = holder != null && !loose.Value && holderDog.Slot >= 0;
        Vector3 to = leashEnd.position, from = to;
        float length = 0f;
        if (show)
        {
            // It mustn't lead to someone who can't be seen
            int hand = holderDog.Slot / 2;
            show = holderItems.InHand(hand) != null && !PlayerSmoke.Hides(holder) && !(holder.TryGetComponent(out PlayerDisguise disguise) && disguise.IsOn);
            from = holderHands.HandPosition(hand);
            length = leashLength * Mathf.Max(holder.transform.lossyScale.y, shown.Shown);
            show &= Vector3.Distance(from, to) < length;
        }
        if (leash.enabled != show) leash.enabled = show;
        if (!show) return;

        float slack = Mathf.Min((length - Vector3.Distance(from, to)) * 0.22f, 0.45f * shown.Shown);
        int last = leash.positionCount - 1;
        for (int i = 0; i <= last; i++)
        {
            float t = i / (float)last;
            leash.SetPosition(i, Vector3.Lerp(from, to, t) + Vector3.down * (slack * 4f * t * (1f - t)));
        }
        leash.widthMultiplier = leashWidth * shown.Shown;
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void BiteRpc() => sinceBite = 0f;

    [Rpc(SendTo.ClientsAndHost)]
    private void BarkRpc() => sinceBark = 0f;

    [Rpc(SendTo.ClientsAndHost)]
    private void JumpedRpc(Vector3 from, Vector3 to)
    {
        Instantiate(puff, from + Vector3.up * (0.5f * shown.Shown), Quaternion.identity);
        Instantiate(puff, to + Vector3.up * (0.5f * shown.Shown), Quaternion.identity);
    }

    public override void OnNetworkDespawn()
    {
        if (NetworkManager.ShutdownInProgress || MatchManager.Instance == null || MatchManager.Instance.State.Value != MatchState.Running) return;
        foreach (Renderer part in model.GetComponentsInChildren<Renderer>()) Debris.Spawn(debris, part);
    }
}
