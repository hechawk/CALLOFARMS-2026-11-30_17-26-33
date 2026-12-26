using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// Someone's dead body, and the zombie it becomes when a Zombie power raises it. Bodies only lie around while somebody in the match has that power.
// The server walks it and bites; every client builds it from the dead player's parts and animates it.
public class Zombie : NetworkBehaviour, IDamageable, ISizeChangeable, ICopyable
{
    private enum State : byte { Body, Rising, Up, Fallen }

    [Header("Looks")]
    [SerializeField] private PlayerLoadout loadout;
    [SerializeField] private BodyPartLibrary library;
    [SerializeField] private ModularCharacter character;
    [SerializeField] private Animator animator;
    [SerializeField] private Collider solid;
    [Tooltip("Around it once it's up, in the colour of its side")]
    [SerializeField] private ParticleSystem wisps;
    [SerializeField] private Color friendColor = Color.green;
    [SerializeField] private Color enemyColor = Color.red;
    [Tooltip("From the zombie to whoever drains it")]
    [SerializeField] private PowerBeam drainBeam;

    public static readonly List<Zombie> All = new();

    private readonly NetworkVariable<Loadout> parts = new();
    private readonly NetworkVariable<float> size = new(1f);
    private readonly NetworkVariable<State> state = new();
    private readonly NetworkVariable<bool> onBack = new();
    private readonly NetworkVariable<ulong> who = new();
    private readonly NetworkVariable<NetworkObjectReference> master = new();

    // Server only
    private ZombieRaiseEffect settings;
    private PlayerNetwork owner;
    private Walker walker;
    private Movement target, unreachable;
    private float ignoreUntil, triedSince;      // for someone it can't get to
    private float nextLook, nextBite, biteAt;
    private float changedAt;
    private bool following;

    // 0 = dead, 1 = full
    public float Strength { get; private set; } = 1f;
    public float ServerHealthLeft => Strength * settings.health * size.Value;

    public bool IsBody => IsSpawned && state.Value == State.Body;
    public bool IsUp => IsSpawned && state.Value is (State.Rising or State.Up);
    public ulong Who => who.Value;              // the player it was
    public PlayerNetwork ServerOwner => IsUp ? owner : null;
    public Vector3 Middle => transform.position + Vector3.up * ((IsBody ? 0.3f : 1.2f) * size.Value);

    private Tempo tempo;
    private float clock;            // its own, because time can be slowed or stopped for it

    private const float LookInterval = 0.25f;
    private const float GiveUpTime = 2f, IgnoreTime = 3f;
    private const float FallenTime = 2.5f, RiseTime = 1.6f;
    private const float LyingTime = 0.97f;      // how far through the fall it lies

    // ---------------- Server ----------------

    // Before spawning it
    public void ServerSetUp(ZombieRaiseEffect effect, Loadout look, ulong player, float startSize, bool fellBack)
    {
        settings = effect;
        parts.Value = look;
        who.Value = player;
        size.Value = startSize;
        onBack.Value = fellBack;
        walker = new Walker(transform);
    }

    public void ServerRaise(PlayerNetwork by, ZombieRaiseEffect effect)
    {
        settings = effect;
        owner = by;
        master.Value = by.NetworkObject;
        if (OwnerClientId != by.OwnerClientId) NetworkObject.ChangeOwnership(by.OwnerClientId);   // so it goes away if they leave
        Strength = 1f;
        Enter(State.Rising);
    }

    public string CopyName => IsUp ? "zombie" : null;

    public CopyRecipe ServerCopy()
    {
        ZombieRaiseEffect effect = settings;
        NetworkObject prefab = Copies.PrefabOf(NetworkObject);
        Loadout look = parts.Value;
        ulong was = who.Value;
        float itsSize = size.Value;
        return (by, ground, facing) =>
        {
            NetworkObject copy = Copies.Spawn(prefab, by, ground, facing, o => o.GetComponent<Zombie>().ServerSetUp(effect, look, was, itsSize, true));
            copy.GetComponent<Zombie>().ServerRaise(by, effect);
            return copy;
        };
    }

    private void Enter(State next)
    {
        state.Value = next;
        changedAt = clock;
        biteAt = 0f;
        target = null;
    }

    // Its owner and their allies can't hurt it
    public bool ServerTakeDamage(in DamageInfo info)
    {
        if (ServerOwner == null || info.amount <= 0 || info.attackerClientId == OwnerClientId || PlayerTeam.IsFriendly(info.attackerClientId, owner)) return false;
        Hurt(info.amount);
        return true;
    }

    private void Hurt(float amount)
    {
        Strength -= amount / (settings.health * size.Value);
        if (Strength <= 0.001f) Enter(State.Fallen);
    }

    // How much it gave
    public float ServerDrain(float amount)
    {
        amount = Mathf.Min(amount, ServerHealthLeft);
        DrainRpc();
        Hurt(amount);
        return amount;
    }

    public void ServerChangeScale(in SizeInfo info)
    {
        if (IsServer && IsSpawned) size.Value = info.Apply(size.Value);
    }

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned || tempo.Stopped) return;
        clock += Time.fixedDeltaTime * tempo.Pace;
        float since = clock - changedAt;

        if (state.Value == State.Up)
        {
            if (biteAt > 0f) Bite();
            else if (!Hunt()) Follow();
        }
        else
        {
            walker.Stand();
            if (state.Value == State.Rising && since >= RiseTime) Enter(State.Up);
            else if ((state.Value == State.Body && since >= settings.bodyTime) || (state.Value == State.Fallen && since >= FallenTime)) { NetworkObject.Despawn(); return; }
        }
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

        if (CanBite(target, 1f))
        {
            triedSince = clock;
            walker.Stand();
            walker.TurnTo(target.transform.position - transform.position, settings.turnSpeed * tempo.Pace);
            if (clock >= nextBite && IsFacing(target))
            {
                biteAt = clock + settings.windUp;
                SwingRpc();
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
            from = Middle
        });
        if (hurt && owner != null) owner.BroadcastEvent(PlayerEvent.Hit, target.transform.position);
    }

    // Shuffles after its owner, without crowding them
    private void Follow()
    {
        if (owner == null || owner.GetComponent<Health>().IsDead || DuelArena.Separates(transform.position, owner.transform.position)) { walker.Stand(); return; }

        float away = Vector3.Distance(Feet(owner), transform.position), near = settings.followDistance * Mathf.Max(1f, size.Value);
        if (away > near * 1.6f) following = true;
        else if (away < near) following = false;
        if (following) walker.WalkTo(Feet(owner), settings.speed * tempo.Pace, settings.turnSpeed * tempo.Pace);
        else walker.Stand();
        KeepApart();
    }

    // They would all end up in the same place
    private void KeepApart()
    {
        foreach (Zombie other in All)
        {
            if (other == this || other.state.Value != State.Up) continue;
            Vector3 way = Flat(transform.position - other.transform.position);
            float room = 0.5f * (size.Value + other.size.Value);
            if (way.magnitude >= room) continue;
            if (way.sqrMagnitude < 0.0001f) way = transform.right * 0.01f;
            way = way.normalized * (1.5f * Time.fixedDeltaTime * tempo.Pace);
            if (!PlaceObjectEffect.TryHit(Middle, way.normalized, 0.5f * size.Value, out _)) walker.Shift(way);
        }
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
        Vector3.Distance(transform.position, other.transform.position) <= settings.huntRange && !DuelArena.Separates(transform.position, other.transform.position);

    private bool CanBite(Movement other, float margin)
    {
        float theirSize = other.transform.lossyScale.y;
        Vector3 to = other.transform.position - transform.position;
        if (Flat(to).magnitude > (settings.reach * size.Value + 0.5f * theirSize) * margin) return false;

        // Their feet not above its hands, their head no lower than its feet
        if (to.y - theirSize > 1.8f * size.Value || to.y + theirSize < 0f) return false;
        Vector3 way = other.transform.position - Middle;
        return !PlaceObjectEffect.TryHit(Middle, way.normalized, way.magnitude, out _);   // not through walls
    }

    private bool IsFacing(Movement other) => Vector3.Angle(transform.forward, Flat(other.transform.position - transform.position)) < 40f;

    private static Vector3 Feet(Component someone) => someone.transform.position + Vector3.down * someone.transform.lossyScale.y;
    private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

    // ---------------- Every client ----------------

    private static readonly int MoveY = Animator.StringToHash("MoveY"), Speed = Animator.StringToHash("Speed"), PlaybackSpeed = Animator.StringToHash("PlaybackSpeed");
    private static readonly int Dead = Animator.StringToHash("Dead"), FallBack = Animator.StringToHash("FallBack");
    private static readonly int DeathState = Animator.StringToHash("Death");

    private class Arm { public Transform upper, fore, hand; public float side; }
    private readonly List<Arm> arms = new();
    private Transform spine, head;

    private SmoothSize shown;
    private State shownState;
    private float shownClock, sinceChange, sinceSwing = 10f, sinceDrain = 10f;
    private float reaching, walking;
    private Vector3 lastPosition;
    private PowerBeam beam;
    private NetworkObject drainer;

    private void Awake() => tempo = GetComponent<Tempo>();

    public override void OnNetworkSpawn()
    {
        All.Add(this);
        shown.Set(size.Value);
        transform.localScale = Vector3.one * size.Value;
        lastPosition = transform.position;
        loadout.Apply(parts.Value, library);

        foreach (Transform bone in animator.GetComponentsInChildren<Transform>())
        {
            if (bone.name.EndsWith(":Spine1")) spine = bone;
            else if (bone.name.EndsWith(":Head")) head = bone;
        }
        AddArm("Left", -1f);
        AddArm("Right", 1f);

        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        animator.SetFloat(PlaybackSpeed, 1.3f);
        animator.SetFloat(FallBack, onBack.Value ? 1f : 0f);
        animator.SetBool(Dead, true);
        shownState = state.Value;
        if (shownState != State.Body) ShowState();   // seen for the first time by someone who joined later
    }

    private void AddArm(string side, float sign)
    {
        var arm = new Arm { side = sign };
        foreach (Transform bone in animator.GetComponentsInChildren<Transform>())
        {
            if (bone.name.EndsWith(":" + side + "Arm")) arm.upper = bone;
            else if (bone.name.EndsWith(":" + side + "ForeArm")) arm.fore = bone;
            else if (bone.name.EndsWith(":" + side + "Hand")) arm.hand = bone;
        }
        arms.Add(arm);
    }

    private void ShowState()
    {
        shownState = state.Value;
        sinceChange = 0f;
        bool up = shownState is State.Rising or State.Up;
        solid.enabled = up;
        if (up || shownState == State.Fallen) ZombieLook.Tint(character.Parts, true);

        if (up)
        {
            // Green for its owner and their allies, red for everyone else
            NetworkObject viewer = NetworkManager.LocalClient?.PlayerObject;
            bool friend = viewer != null && master.Value.TryGet(out NetworkObject its) && (its == viewer || PlayerTeam.Allied(its, viewer));
            ParticleSystem.MainModule main = wisps.main;
            main.startColor = friend ? friendColor : enemyColor;
            if (!wisps.isPlaying) wisps.Play();
        }
        else wisps.Stop();

        animator.SetBool(Dead, shownState != State.Up);
        if (shownState == State.Up) animator.CrossFadeInFixedTime("Idle", 0.15f, 0);
    }

    private void Update()
    {
        if (!IsSpawned) return;
        if (shown.MoveTowards(size.Value)) transform.localScale = Vector3.one * shown.Shown;
        if (shownState != state.Value) ShowState();

        float time = Time.deltaTime * tempo.Pace;
        shownClock += time;
        sinceChange += time;
        sinceSwing += time;
        sinceDrain += Time.deltaTime;

        float moved = Flat(transform.position - lastPosition).magnitude;
        lastPosition = transform.position;
        float speed = Time.deltaTime > 0f ? moved / Time.deltaTime / shown.Shown : 0f;
        walking = Mathf.Lerp(walking, Mathf.Clamp01(speed / 5f), 1f - Mathf.Exp(-10f * Time.deltaTime));

        // Bodies lie at the end of the fall, and get up by playing it backwards
        if (shownState is State.Body or State.Rising)
        {
            float rise = shownState == State.Body ? 0f : Mathf.Clamp01(sinceChange / RiseTime);
            animator.speed = 0f;
            animator.Play(DeathState, 0, LyingTime * (1f - Mathf.SmoothStep(0f, 1f, rise)));
        }
        else animator.speed = tempo.Pace;
        animator.SetFloat(MoveY, walking);
        animator.SetFloat(Speed, walking);

        reaching = Mathf.MoveTowards(reaching, shownState == State.Up ? 1f : 0f, Time.deltaTime * 3f);
        UpdateDrain();
    }

    // Both arms out in front, up and then down for an attack, swaying from side to side
    private void LateUpdate()
    {
        if (!IsSpawned || reaching <= 0f) return;
        float ease = Mathf.SmoothStep(0f, 1f, reaching);
        float raise = Mathf.Clamp01(sinceSwing / 0.35f) * Mathf.Clamp01((0.5f - sinceSwing) / 0.1f);
        float strike = Mathf.Clamp01((sinceSwing - 0.4f) / 0.1f) * Mathf.Clamp01((0.8f - sinceSwing) / 0.3f);
        float sway = Mathf.Sin(shownClock * 2.6f);

        if (spine != null) spine.rotation = Quaternion.AngleAxis(ease * sway * 6f, transform.forward) * Quaternion.AngleAxis(ease * (10f - 14f * raise + 22f * strike), transform.right) * spine.rotation;
        if (head != null) head.rotation = Quaternion.AngleAxis(ease * (16f + 5f * Mathf.Sin(shownClock * 1.7f)), transform.forward) * head.rotation;
        foreach (Arm arm in arms)
        {
            if (arm.upper == null || arm.fore == null || arm.hand == null) continue;
            float bob = Mathf.Sin(shownClock * 2.1f + arm.side) * 5f;
            float pitch = (arm.side > 0f ? 4f : -8f) + bob - 60f * raise + 30f * strike;
            Vector3 way = transform.rotation * Quaternion.Euler(pitch, arm.side * 6f, 0f) * Vector3.forward;
            Point(arm.upper, arm.fore, way, ease);
            Point(arm.fore, arm.hand, Quaternion.AngleAxis(-8f, transform.right) * way, ease);
            arm.hand.rotation = Quaternion.AngleAxis(25f * ease, transform.right) * arm.hand.rotation;
        }
    }

    private static void Point(Transform bone, Transform end, Vector3 way, float amount) =>
        bone.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(end.position - bone.position, way), amount) * bone.rotation;

    private void UpdateDrain()
    {
        if (sinceDrain > 0.6f || (drainer == null && !master.Value.TryGet(out drainer))) return;
        if (beam == null) beam = Instantiate(drainBeam);
        beam.Fire(() => this != null ? Middle : beam.transform.position, drainer.transform.position + Vector3.down * (0.15f * drainer.transform.lossyScale.y));
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void SwingRpc() => sinceSwing = 0f;

    [Rpc(SendTo.ClientsAndHost)]
    private void DrainRpc() => sinceDrain = 0f;

    public override void OnNetworkDespawn()
    {
        All.Remove(this);
        if (beam != null) Destroy(beam.gameObject);
    }
}
