using Unity.Netcode;
using UnityEngine;

// A dino egg, and the dino that comes out of it. The server grows it, walks it and bites; every client animates it.
// Once hatched it follows its owner, and on command hunts enemies.
public class Dino : NetworkBehaviour, IDamageable, ISizeChangeable, ICopyable
{
    [SerializeField] private Transform egg;
    [SerializeField] private Collider eggSolid;
    [SerializeField] private Transform model;
    [SerializeField] private Collider dinoSolid;
    [SerializeField] private ParticleSystem debris;

    [Header("Moving parts")]
    [SerializeField] private Transform head;
    [SerializeField] private Transform jaw;
    [SerializeField] private Transform tail;
    [SerializeField] private Transform[] legs;
    [Tooltip("Metres per full step, at size 1")]
    [SerializeField] private float stride = 1.7f;
    [Tooltip("Which of the head's materials are the eyes. They're red for everyone but the owner.")]
    [SerializeField] private int eyeMaterial;
    [SerializeField] private Color enemyEye = Color.red;

    private readonly NetworkVariable<float> size = new(1f);
    private readonly NetworkVariable<bool> hatched = new();

    // Server only
    private DinoEggEffect settings;
    private PlayerNetwork owner;
    private Health ownerHealth;
    private readonly Footing footing = new();   // of the egg
    private Walker walker;
    private bool hunting, following;
    private bool alone;                         // a copy: nobody hatches or commands it, so it does that by itself
    private Movement target, unreachable;
    private float ignoreUntil, triedSince;      // for someone it can't get to
    private float grown, nextLook, nextBite, biteAt, inViewTime;

    // 0 = dead, 1 = full
    public float Strength { get; private set; } = 1f;

    private Tempo tempo;
    private float clock;            // its own, because time can be slowed or stopped for it

    private void Awake() => tempo = GetComponent<Tempo>();

    private const float LookInterval = 0.25f;
    private const float GiveUpTime = 2f, IgnoreTime = 3f;
    private const float GrowStep = 0.02f;       // so its size isn't sent all the time
    private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

    // ---------------- Server ----------------

    public void ServerSetUp(PlayerDino player, DinoEggEffect effect, float startSize)
    {
        settings = effect;
        owner = player.GetComponent<PlayerNetwork>();
        ownerHealth = player.GetComponent<Health>();
        size.Value = startSize;
        walker = new Walker(transform);   // now, so the walk map is ready when it hatches
    }

    public string CopyName => hatched.Value ? "dino" : "dino egg";

    public CopyRecipe ServerCopy()
    {
        DinoEggEffect effect = settings;
        NetworkObject prefab = Copies.PrefabOf(NetworkObject);
        float was = size.Value;
        bool isOut = hatched.Value;
        return (by, ground, facing) => Copies.Spawn(prefab, by, ground, facing, o =>
        {
            var copy = o.GetComponent<Dino>();
            copy.ServerSetUp(by.GetComponent<PlayerDino>(), effect, was);
            copy.alone = copy.hunting = true;
            copy.hatched.Value = isOut;
        });
    }

    public void ServerHatch()
    {
        Strength = 1f;
        hatched.Value = true;
    }

    public void ServerCommand()
    {
        hunting = !hunting;
        target = unreachable = null;
        nextLook = 0f;
        RoarRpc();
    }

    // Its owner and their allies can't hurt it
    public bool ServerTakeDamage(in DamageInfo info)
    {
        if (!IsServer || !IsSpawned || settings == null || info.amount <= 0 || info.attackerClientId == OwnerClientId || PlayerTeam.IsFriendly(info.attackerClientId, owner)) return false;
        Strength -= info.amount / ((hatched.Value ? settings.health : settings.eggHealth) * size.Value);
        if (Strength <= 0f) NetworkObject.Despawn();
        return true;
    }

    public void ServerChangeScale(in SizeInfo info)
    {
        if (IsServer && IsSpawned) size.Value = info.Apply(size.Value);
    }

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned || settings == null || tempo.Stopped) return;
        clock += Time.fixedDeltaTime * tempo.Pace;

        if (!hatched.Value)
        {
            footing.Step(transform, 0.3f, 0.05f, false);
            Grow();
        }
        else if (biteAt > 0f) Bite();
        else if (!hunting || !Hunt()) Follow();

        if (transform.position.y < -40f) NetworkObject.Despawn();
    }

    private void Grow()
    {
        if (size.Value >= settings.fullSize)
        {
            if (alone) ServerHatch();
            return;
        }
        grown += (settings.fullSize - settings.startSize) / settings.growTime * Time.fixedDeltaTime * tempo.Pace;
        if (grown < GrowStep) return;
        size.Value = Mathf.Min(size.Value + grown, settings.fullSize);
        grown = 0f;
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

    // Stays beside and a bit behind its owner, out of their view
    private void Follow()
    {
        if (owner == null || ownerHealth.IsDead) { walker.Stand(); return; }

        Transform leader = owner.transform;
        Vector3 to = transform.position - leader.position;
        float near = settings.followDistance + size.Value * 0.5f, distance = Flat(to).magnitude;
        bool inView = distance < near + 1.5f && Vector3.Angle(Flat(to), leader.forward) < 40f;
        inViewTime = inView ? inViewTime + Time.fixedDeltaTime : 0f;
        bool otherFloor = Mathf.Abs(Feet(leader).y - transform.position.y) > 1.5f;

        bool wasFollowing = following;
        if (distance > near + 1.5f || otherFloor || inViewTime > 0.6f) following = true;
        else if (wasFollowing && walker.Arrived && !inView) following = false;

        if (following) walker.WalkTo(Feet(leader) + (leader.right * 0.85f - leader.forward * 0.5f) * near, settings.speed * tempo.Pace, settings.turnSpeed * tempo.Pace);
        else walker.Stand();
    }

    private Movement FindEnemy()
    {
        Movement nearest = null;
        float closest = float.MaxValue;
        foreach (Movement player in FindObjectsByType<Movement>())
        {
            if (!CanHunt(player) || (player == unreachable && clock < ignoreUntil)) continue;
            float distance = Vector3.Distance(transform.position, player.transform.position);
            if (player == target) distance -= 2f;   // doesn't keep changing its mind
            if (distance >= closest) continue;
            closest = distance;
            nearest = player;
        }
        return nearest;
    }

    private bool CanHunt(Movement player) =>
        (owner == null || player.gameObject != owner.gameObject) && !PlayerTeam.Allied(player, owner) && !player.Transformed && !player.GetComponent<Health>().IsDead && !PlayerDisguise.Fools(player, owner) &&
        Vector3.Distance(transform.position, player.transform.position) <= settings.huntRange;

    private bool CanBite(Movement player, float margin)
    {
        float theirSize = player.transform.lossyScale.y;
        Vector3 to = player.transform.position - transform.position;
        if (Flat(to).magnitude > (settings.biteReach * size.Value + 0.5f * theirSize) * margin) return false;

        // Their feet no higher than its head, their head no lower than its feet
        if (to.y - theirSize > 1.5f * size.Value || to.y + theirSize < 0f) return false;
        Vector3 from = transform.position + Vector3.up * (0.8f * size.Value), way = player.transform.position - from;
        return !PlaceObjectEffect.TryHit(from, way.normalized, way.magnitude, out _);   // not through walls
    }

    private bool IsFacing(Movement player) => Vector3.Angle(transform.forward, Flat(player.transform.position - transform.position)) < 40f;

    private static Vector3 Feet(Component player) => player.transform.position + Vector3.down * player.transform.lossyScale.y;
    private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

    // ---------------- Every client ----------------

    private SmoothSize shown;
    private float shownClock;
    private bool shownHatched;
    private float emerged;           // 0 = just out of the egg, 1 = full
    private float sinceBite = 10f, sinceRoar = 10f;
    private float steps, walking;
    private Vector3 lastPosition;

    public override void OnNetworkSpawn()
    {
        shown.Set(size.Value);
        transform.localScale = Vector3.one * size.Value;
        lastPosition = transform.position;
        shownHatched = hatched.Value;   // someone joining late doesn't see it hatch
        emerged = 1f;
        ShowStage();

        if (IsOwner) return;
        var block = new MaterialPropertyBlock();
        block.SetColor(BaseColor, enemyEye);
        head.GetComponentInChildren<Renderer>().SetPropertyBlock(block, eyeMaterial);
    }

    private void ShowStage()
    {
        egg.gameObject.SetActive(!shownHatched);
        eggSolid.enabled = !shownHatched;
        model.gameObject.SetActive(shownHatched);
        dinoSolid.enabled = shownHatched;
    }

    private void Update()
    {
        if (!IsSpawned) return;
        if (shown.MoveTowards(size.Value)) transform.localScale = Vector3.one * shown.Shown;

        shownClock += Time.deltaTime * tempo.Pace;
        if (hatched.Value != shownHatched)
        {
            BreakApart(egg);
            shownHatched = hatched.Value;
            emerged = 0f;
            sinceRoar = 0f;
            ShowStage();
        }
        if (shownHatched) Animate();
        else Wobble();
    }

    // More and more as it gets bigger
    private void Wobble()
    {
        float strength = Mathf.InverseLerp(0.3f, 2f, shown.Shown) * Mathf.Clamp01(Mathf.Sin(shownClock * 1.7f) * 3f - 1.6f);
        egg.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(shownClock * 26f) * 7f * strength);
    }

    private void Animate()
    {
        emerged = Mathf.MoveTowards(emerged, 1f, Time.deltaTime / 0.35f);
        sinceBite += Time.deltaTime * tempo.Pace;
        sinceRoar += Time.deltaTime * tempo.Pace;

        float moved = Flat(transform.position - lastPosition).magnitude;
        lastPosition = transform.position;
        float speed = Time.deltaTime > 0f ? moved / Time.deltaTime : 0f;
        if (!tempo.Stopped) walking = Mathf.Lerp(walking, Mathf.Clamp01(speed / 3f), 1f - Mathf.Exp(-10f * Time.deltaTime));
        steps += moved / (stride * shown.Shown) * Mathf.PI * 2f;

        for (int i = 0; i < legs.Length; i++)
            legs[i].localRotation = Quaternion.Euler(Mathf.Sin(steps + i * Mathf.PI) * 38f * walking, 0f, 0f);
        model.localPosition = Vector3.up * (Mathf.Abs(Mathf.Cos(steps)) * 0.06f * walking);
        model.localScale = Vector3.one * Mathf.SmoothStep(0.2f, 1f, emerged);

        // The bite: head back and mouth open, then forwards and shut
        float back = Mathf.Clamp01(sinceBite / 0.25f) * Mathf.Clamp01((0.4f - sinceBite) / 0.1f);
        float forward = Mathf.Clamp01((sinceBite - 0.3f) / 0.08f) * Mathf.Clamp01((0.6f - sinceBite) / 0.2f);
        float roar = Mathf.Clamp01(sinceRoar / 0.15f) * Mathf.Clamp01((0.9f - sinceRoar) / 0.2f);
        float breath = Mathf.Sin(shownClock * 2f);
        model.localRotation = Quaternion.Euler(-10f * back + 14f * forward - 12f * roar + breath, 0f, 0f);
        head.localRotation = Quaternion.Euler(-22f * back + 18f * forward - 25f * roar + 5f * Mathf.Sin(steps * 2f) * walking, 0f, roar * Mathf.Sin(shownClock * 40f) * 3f);
        jaw.localRotation = Quaternion.Euler(38f * Mathf.Max(back, roar) + 2f, 0f, 0f);
        tail.localRotation = Quaternion.Euler(breath * 3f, Mathf.Sin(walking > 0.2f ? steps : shownClock * 1.5f) * 14f, 0f);
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void BiteRpc() => sinceBite = 0f;

    [Rpc(SendTo.ClientsAndHost)]
    private void RoarRpc() => sinceRoar = 0f;

    private void BreakApart(Transform broken)
    {
        foreach (Renderer part in broken.GetComponentsInChildren<Renderer>()) Debris.Spawn(debris, part);
    }

    public override void OnNetworkDespawn()
    {
        if (NetworkManager.ShutdownInProgress || MatchManager.Instance == null || MatchManager.Instance.State.Value != MatchState.Running) return;
        BreakApart(shownHatched ? model : egg);
    }
}
