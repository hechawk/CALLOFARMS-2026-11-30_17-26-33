using Unity.Netcode;
using UnityEngine;

// A copy of a player: one of its owner that runs around and attacks enemies, or a decoy of anyone that only stands there.
// The server moves it and attacks; every client builds it from the real player and what's in their hands.
public class PlayerClone : NetworkBehaviour, IDamageable, ISizeChangeable, ICopyable
{
    [Tooltip("Where it appears and disappears")]
    [SerializeField] private ParticleSystem puff;

    private readonly NetworkVariable<NetworkObjectReference> original = new();
    private readonly NetworkVariable<float> size = new(1f);
    private readonly NetworkVariable<bool> aiming = new();

    // Server only
    private CloneSelfEffect fighting;           // null = a decoy
    private PlayerNetwork owner;
    private Walker walker;
    private TurretGun gun;                      // null = it has none, so it punches
    private Movement target, unreachable;
    private float health, strength = 1f;
    private float ignoreUntil, triedSince, nextLook, nextPunch, punchAt;
    private Vector3 goal;                       // where it wanders to
    private float wanderUntil, waitUntil;
    private float sideways = 1f, turnAroundAt;

    private Tempo tempo;
    private float clock;                        // its own, because time can be slowed or stopped for it

    private const float LookInterval = 0.25f, GiveUpTime = 2f, IgnoreTime = 3f;
    private const float WalkSpeed = 5f, RunSpeed = 9f, TurnSpeed = 540f, PunchReach = 1.1f, WindUp = 0.2f;

    private Vector3 Eye => transform.position + Vector3.up * (1.55f * size.Value);

    private void Awake() => tempo = GetComponent<Tempo>();

    // ---------------- Server ----------------

    // fighting: null = it only stands there
    public static CopyRecipe Recipe(NetworkObject player, PlayerClone prefab, float health, float size, CloneSelfEffect fighting) => (by, ground, facing) =>
    {
        if (player == null || !player.IsSpawned) return null;
        return Copies.Spawn(prefab.GetComponent<NetworkObject>(), by, ground, facing, o => o.GetComponent<PlayerClone>().SetUp(player, by, health, size, fighting));
    };

    private void SetUp(NetworkObject player, PlayerNetwork by, float startHealth, float startSize, CloneSelfEffect effect)
    {
        original.Value = player;
        owner = by;
        health = startHealth;
        size.Value = startSize;
        fighting = effect;
        walker = new Walker(transform);
        if (effect != null && GunHand(player) >= 0) gun = new TurretGun(by, effect.range, effect.aimTime, effect.spread, effect.shotDamage);
    }

    public string CopyName => original.Value.TryGet(out NetworkObject player) ? GameHUD.NameOf(player.OwnerClientId) : null;

    public CopyRecipe ServerCopy() =>
        original.Value.TryGet(out NetworkObject player) ? Recipe(player, Copies.PrefabOf(NetworkObject).GetComponent<PlayerClone>(), health, size.Value, fighting) : null;

    private static int GunHand(NetworkObject player)
    {
        var loadout = player.GetComponent<PlayerLoadout>();
        return PowerController.GunIn(loadout.rightArm) != null ? 1 : PowerController.GunIn(loadout.leftArm) != null ? 0 : -1;
    }

    // Its owner and their allies can't hurt it
    public bool ServerTakeDamage(in DamageInfo info)
    {
        if (!IsServer || !IsSpawned || info.amount <= 0 || info.attackerClientId == OwnerClientId || PlayerTeam.IsFriendly(info.attackerClientId, owner)) return false;
        strength -= info.amount / (health * size.Value);
        if (strength <= 0.001f) NetworkObject.Despawn();
        else HitRpc();
        return true;
    }

    public void ServerChangeScale(in SizeInfo info)
    {
        if (IsServer && IsSpawned) size.Value = info.Apply(size.Value);
    }

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned || tempo.Stopped) return;
        float step = Time.fixedDeltaTime * tempo.Pace;
        clock += step;
        gun?.Advance(step);

        bool shooting = false;
        if (fighting == null) walker.Stand();
        else if (punchAt > 0f) Punch();
        else if (gun != null && Shoot(step)) shooting = true;
        else if (!Hunt()) Wander();
        if (aiming.Value != shooting) aiming.Value = shooting;

        if (transform.position.y < -40f) NetworkObject.Despawn();
    }

    // Steps from side to side while it shoots, like a player would. False if it can't see anybody.
    private bool Shoot(float step)
    {
        if (!gun.Track(Eye, transform.forward, 180f, this) || DuelArena.Separates(transform.position, gun.AimPoint)) return false;
        Vector3 aim = gun.AimPoint - Eye;
        walker.Stand();
        walker.TurnTo(aim, TurnSpeed * tempo.Pace);
        triedSince = clock;

        if (clock >= turnAroundAt)
        {
            sideways = -sideways;
            turnAroundAt = clock + Random.Range(0.6f, 1.6f);
        }
        Vector3 way = transform.right * sideways, middle = transform.position + Vector3.up * size.Value;
        float far = 0.6f * size.Value;
        bool free = !PlaceObjectEffect.TryHit(middle, way, far, out _) && PlaceObjectEffect.TryHit(middle + way * far, Vector3.down, size.Value + 0.6f, out _);
        if (free) walker.Shift(way * (3.5f * step));
        else turnAroundAt = Mathf.Min(turnAroundAt, clock + 0.1f);

        if (Vector3.Angle(transform.forward, Flat(aim)) < 10f && gun.TryFire(fighting.shotInterval)) ShotRpc(gun.Shoot(Eye, aim, size.Value, this));
        return true;
    }

    // Runs to the nearest enemy, and hits them if it has no gun. False if there's nobody to go after.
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

        if (gun == null && CanPunch(target, 1f))
        {
            triedSince = clock;
            walker.Stand();
            walker.TurnTo(target.transform.position - transform.position, TurnSpeed * tempo.Pace);
            if (clock >= nextPunch && IsFacing(target))
            {
                punchAt = clock + WindUp;
                PunchRpc(Random.Range(0, 2));
            }
            return true;
        }

        walker.WalkTo(Feet(target), RunSpeed * tempo.Pace, TurnSpeed * tempo.Pace);
        if (walker.Reaches) triedSince = clock;
        else if (clock - triedSince > GiveUpTime)
        {
            unreachable = target;
            ignoreUntil = clock + IgnoreTime;
            nextLook = 0f;
        }
        return true;
    }

    private void Punch()
    {
        walker.Stand();
        if (clock < punchAt) return;
        punchAt = 0f;
        nextPunch = clock + fighting.punchInterval - WindUp;
        if (target == null || !CanHunt(target) || !CanPunch(target, 1.2f) || !IsFacing(target)) return;

        bool hurt = target.GetComponent<Health>().ServerTakeDamage(new DamageInfo
        {
            amount = Mathf.Max(1, Mathf.RoundToInt(fighting.punchDamage * size.Value)),
            attackerClientId = OwnerClientId,
            hitPoint = target.transform.position,
            from = Eye
        });
        if (hurt && owner != null) owner.BroadcastEvent(PlayerEvent.Hit, target.transform.position);
    }

    // From place to place around its owner, with breaks, so it looks like somebody is playing it
    private void Wander()
    {
        if (owner == null || DuelArena.Separates(transform.position, owner.transform.position)) { walker.Stand(); return; }

        bool farAway = Vector3.Distance(transform.position, owner.transform.position) > fighting.wanderDistance * 1.6f;
        if (clock >= wanderUntil || (farAway && Vector3.Distance(goal, owner.transform.position) > fighting.wanderDistance * 1.2f))
        {
            Vector2 off = Random.insideUnitCircle.normalized * Random.Range(0.4f, 1f) * fighting.wanderDistance;
            goal = Feet(owner) + new Vector3(off.x, 0f, off.y);
            wanderUntil = clock + Random.Range(2.5f, 5f);
            waitUntil = farAway ? 0f : clock + Random.Range(0f, 0.8f);
        }
        if (clock < waitUntil || Flat(goal - transform.position).magnitude < 0.4f) walker.Stand();
        else walker.WalkTo(goal, (farAway ? RunSpeed : WalkSpeed) * tempo.Pace, TurnSpeed * tempo.Pace);
    }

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
        owner != null && other.gameObject != owner.gameObject && !PlayerTeam.Allied(other, owner) && !other.Transformed && !other.GetComponent<Health>().IsDead && !PlayerDisguise.Fools(other, owner) &&
        Vector3.Distance(transform.position, other.transform.position) <= fighting.huntRange && !DuelArena.Separates(transform.position, other.transform.position);

    private bool CanPunch(Movement other, float margin)
    {
        float theirSize = other.transform.lossyScale.y;
        Vector3 to = other.transform.position - transform.position;
        if (Flat(to).magnitude > (PunchReach * size.Value + 0.5f * theirSize) * margin || to.y - theirSize > 1.8f * size.Value || to.y + theirSize < 0f) return false;
        Vector3 way = other.transform.position - Eye;
        return !PlaceObjectEffect.TryHit(Eye, way.normalized, way.magnitude, out _);   // not through walls
    }

    private bool IsFacing(Movement other) => Vector3.Angle(transform.forward, Flat(other.transform.position - transform.position)) < 40f;

    private static Vector3 Feet(Component someone) => someone.transform.position + Vector3.down * someone.transform.lossyScale.y;
    private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

    // ---------------- Every client ----------------

    private static readonly int MoveX = Animator.StringToHash("MoveX"), MoveY = Animator.StringToHash("MoveY"), Speed = Animator.StringToHash("Speed"), PlaybackSpeed = Animator.StringToHash("PlaybackSpeed");
    private static readonly int HitX = Animator.StringToHash("HitX"), HitY = Animator.StringToHash("HitY"), Hit = Animator.StringToHash("Hit");
    private static readonly int[] Aim = { Animator.StringToHash("AimL"), Animator.StringToHash("AimR") }, Cast = { Animator.StringToHash("CastL"), Animator.StringToHash("CastR") };
    private static readonly int AimFire = Animator.StringToHash("GunAimFire");

    private Animator animator;
    private GunView shownGun;
    private int gunHand = -1;
    private BulletTracer tracer;
    private SmoothSize shown;
    private Vector3 lastPosition;
    private Vector2 moving;

    public override void OnNetworkSpawn()
    {
        shown.Set(size.Value);
        transform.localScale = Vector3.one * size.Value;
        lastPosition = transform.position;
        Puff();
        if (!original.Value.TryGet(out NetworkObject player)) return;

        animator = PlayerDisguise.CopyLook(player.GetComponent<PlayerDisguise>(), transform, false);
        animator.SetFloat(PlaybackSpeed, 1.8f);
        gunHand = GunHand(player);
        if (gunHand < 0) return;
        foreach (GunView g in animator.GetComponentsInChildren<GunView>(true))
            for (Transform t = g.transform; t != animator.transform; t = t.parent)
                if (t.name.EndsWith(gunHand == 0 ? "LeftHand" : "RightHand")) shownGun = g;
    }

    private void Update()
    {
        if (!IsSpawned) return;
        if (shown.MoveTowards(size.Value)) transform.localScale = Vector3.one * shown.Shown;
        if (animator == null || Time.deltaTime <= 0f) return;

        // 1 = walking, 2 = sprinting, like PlayerAnimator
        Vector3 local = Quaternion.Inverse(transform.rotation) * Flat(transform.position - lastPosition) / (Time.deltaTime * WalkSpeed);
        lastPosition = transform.position;
        animator.speed = tempo.Pace;
        if (tempo.Stopped) return;
        moving = Vector2.Lerp(moving, Vector2.ClampMagnitude(new Vector2(local.x, local.z), 2f), 1f - Mathf.Exp(-10f * Time.deltaTime));
        animator.SetFloat(MoveX, moving.x);
        animator.SetFloat(MoveY, moving.y);
        animator.SetFloat(Speed, moving.magnitude);
        if (gunHand >= 0) animator.SetBool(Aim[gunHand], aiming.Value);
    }

    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Unreliable)]
    private void ShotRpc(Vector3 end)
    {
        if (shownGun == null || animator == null) return;
        animator.CrossFadeInFixedTime(AimFire, 0.02f, 1 + gunHand, 0f);
        shownGun.Fire();
        if (shownGun.Tracer == null) return;
        if (tracer == null) tracer = Instantiate(shownGun.Tracer);
        tracer.Fire(() => shownGun != null ? shownGun.Muzzle.position : end, end, shown.Shown);
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void PunchRpc(int hand)
    {
        if (animator != null) animator.SetTrigger(Cast[hand]);
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void HitRpc()
    {
        if (animator == null) return;
        animator.SetFloat(HitX, 0f);
        animator.SetFloat(HitY, 1f);
        animator.SetTrigger(Hit);
    }

    private void Puff()
    {
        ParticleSystem smoke = Instantiate(puff, transform.position + Vector3.up * (1.08f * size.Value), Quaternion.identity);
        smoke.transform.localScale = Vector3.one * size.Value;
    }

    public override void OnNetworkDespawn()
    {
        if (tracer != null) Destroy(tracer.gameObject);
        if (NetworkManager.ShutdownInProgress || MatchManager.Instance == null || MatchManager.Instance.State.Value != MatchState.Running) return;
        Puff();
    }
}
