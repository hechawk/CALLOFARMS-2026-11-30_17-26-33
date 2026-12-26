using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// A plastic soldier from the Toygun. The server flies it, walks it and shoots; every client makes it waddle.
// It hunts by itself, stays with its owner when there's nobody around, and goes back into the gun when called.
public class ToySoldier : NetworkBehaviour, IDamageable, ISizeChangeable, ICopyable
{
    private enum State : byte { Flying, GettingUp, Fighting, Returning, FlyingHome }

    [SerializeField] private Transform model;
    [SerializeField] private Renderer look;
    [SerializeField] private Collider solid;
    [SerializeField] private Transform muzzle;
    [SerializeField] private ParticleSystem debris;
    [SerializeField] private PowerBeam tracerPrefab;
    [Tooltip("Its own colour is the owner's, everyone else sees this one")]
    [SerializeField] private Color enemyColor = new Color(0.75f, 0.55f, 0.3f);
    [Tooltip("Metres per waddle, at normal size")]
    [SerializeField] private float stride = 0.55f;

    private readonly NetworkVariable<float> size = new(1f);      // how many times its normal size
    private readonly NetworkVariable<State> state = new();

    // Server only
    private static readonly List<ToySoldier> all = new();
    private static readonly RaycastHit[] hits = new RaycastHit[16];
    private ToyShootEffect settings;
    private PlayerToys toys;
    private PlayerNetwork owner;
    private Health ownerHealth;
    private Walker walker;
    private TurretGun gun;
    private Vector3 velocity;
    private float strength = 1f;     // 0 = broken, 1 = full
    private bool called, following;
    private Movement target, unreachable;
    private float stateTime, nextLook, triedSince, ignoreUntil;
    private float place;             // its own angle around whoever it walks to, so they spread out

    private Tempo tempo;
    private float clock;             // its own, because time can be slowed or stopped for it

    private const float LookInterval = 0.25f, GiveUpTime = 2f, IgnoreTime = 3f, FiringAngle = 8f;
    private const float Radius = 0.1f, EyeHeight = 0.33f;
    private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

    private void Awake() => tempo = GetComponent<Tempo>();

    // ---------------- Server ----------------

    // Before spawning it
    public void ServerSetUp(PlayerToys player, ToyShootEffect effect, float startSize, Vector3 startVelocity)
    {
        settings = effect;
        toys = player;
        owner = player.GetComponent<PlayerNetwork>();
        ownerHealth = player.GetComponent<Health>();
        size.Value = startSize;
        velocity = startVelocity;
        place = Random.Range(0f, 360f);
        walker = new Walker(transform);
        gun = new TurretGun(owner, Random.Range(effect.minRange, effect.maxRange), effect.aimTime, effect.spread, effect.damage);
    }

    public string CopyName => "toy soldier";

    public CopyRecipe ServerCopy()
    {
        ToyShootEffect effect = settings;
        NetworkObject prefab = Copies.PrefabOf(NetworkObject);
        float was = size.Value;
        return (by, ground, facing) => Copies.Spawn(prefab, by, ground + Vector3.up * 0.3f, facing, o => o.GetComponent<ToySoldier>().ServerSetUp(by.GetComponent<PlayerToys>(), effect, was, Vector3.zero));
    }

    // False if it was already on its way
    public bool ServerReturn()
    {
        if (called) return false;
        return called = true;
    }

    // Its owner and their allies can't hurt it
    public bool ServerTakeDamage(in DamageInfo info)
    {
        if (!IsServer || !IsSpawned || state.Value == State.FlyingHome || info.amount <= 0 || info.attackerClientId == OwnerClientId || PlayerTeam.IsFriendly(info.attackerClientId, owner)) return false;
        strength -= info.amount / (settings.health * size.Value);
        if (strength <= 0f) NetworkObject.Despawn();
        return true;
    }

    // Rays go from 1 to 2, and it grows a lot more than that: a toy twice its size would still be tiny
    public void ServerChangeScale(in SizeInfo info)
    {
        if (!IsServer || !IsSpawned) return;
        float more = settings.grownScale - 1f, now = size.Value;
        float next = info.Apply(now <= 1f ? now : 1f + (now - 1f) / more);
        size.Value = next <= 1f ? next : 1f + (next - 1f) * more;
    }

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned || tempo.Stopped) return;
        float step = Time.fixedDeltaTime * tempo.Pace;
        clock += step;
        stateTime += step;
        gun.Advance(step);

        switch (state.Value)
        {
            case State.Flying: Fly(step); break;
            case State.GettingUp:
                walker.Stand();
                if (stateTime >= settings.getUpTime) Enter(State.Fighting);
                break;
            case State.Fighting:
                if (called) Enter(State.Returning);
                else if (!Fight()) Follow();
                KeepApart(step);
                break;
            case State.Returning: WalkHome(); KeepApart(step); break;
            case State.FlyingHome: FlyHome(step); break;
        }
        if (IsSpawned && transform.position.y < -40f) NetworkObject.Despawn();
    }

    private void Enter(State next)
    {
        state.Value = next;
        stateTime = 0f;
    }

    // Bounces off walls and people until it touches a floor
    private void Fly(float step)
    {
        velocity += Vector3.down * (settings.gravity * step);
        float radius = Radius * size.Value, distance = velocity.magnitude * step;
        Vector3 up = Vector3.up * radius, direction = velocity.normalized;

        int count = Physics.SphereCastNonAlloc(transform.position + up, radius * 0.9f, direction, hits, distance, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        int first = -1;
        for (int i = 0; i < count; i++)
            if (Stops(hits[i], direction) && (first < 0 || hits[i].distance < hits[first].distance)) first = i;

        if (first < 0) { transform.position += velocity * step; return; }

        RaycastHit hit = hits[first];
        transform.position += direction * Mathf.Max(0f, hit.distance - 0.01f);
        bool inside = hit.distance <= 0f;   // no real normal then
        if (!inside && hit.normal.y > 0.6f && hit.collider.GetComponentInParent<Movement>() == null)
        {
            transform.position = new Vector3(transform.position.x, hit.point.y, transform.position.z);
            Enter(State.GettingUp);
            return;
        }
        velocity = Vector3.Reflect(velocity, inside ? -direction : hit.normal) * 0.3f;
    }

    private bool Stops(RaycastHit hit, Vector3 direction)
    {
        if (hit.collider.TryGetComponent(out BubbleDome dome)) return dome.Blocks(transform.position, direction);
        return hit.collider.gameObject.layer != gameObject.layer                    // other soldiers, dinos and bubbles
            && !hit.transform.IsChildOf(owner.transform)
            && hit.collider.GetComponentInParent<Projectile>() == null;
    }

    // False if there's nobody to go after
    private bool Fight()
    {
        float turn = settings.turnSpeed * tempo.Pace;
        Vector3 eye = transform.position + Vector3.up * (EyeHeight * size.Value);
        if (gun.Track(eye, transform.forward, 180f, this))
        {
            Vector3 aim = gun.AimPoint - eye;
            walker.Stand();
            walker.TurnTo(aim, turn);
            triedSince = clock;
            if (Vector3.Angle(transform.forward, Flat(aim)) < FiringAngle && gun.TryFire(settings.fireInterval))
                ShotRpc(gun.Shoot(eye, aim, size.Value, this));
            return true;
        }

        if (target != null && !CanHunt(target)) target = null;
        if (clock >= nextLook)
        {
            nextLook = clock + LookInterval;
            Movement nearest = FindEnemy();
            if (nearest != target) { target = nearest; triedSince = clock; }
        }
        if (target == null) return false;

        walker.WalkTo(Feet(target), Speed, turn);
        if (walker.Reaches) triedSince = clock;
        else if (clock - triedSince > GiveUpTime)
        {
            unreachable = target;
            ignoreUntil = clock + IgnoreTime;
            nextLook = 0f;
        }
        return true;
    }

    private void Follow()
    {
        if (ownerHealth.IsDead) { walker.Stand(); return; }

        // Behind them, each in its own place
        Vector3 spot = Feet(owner) + Quaternion.Euler(0f, owner.transform.eulerAngles.y + 90f + place * 0.5f, 0f) * Vector3.forward * (settings.followDistance * owner.transform.lossyScale.x);
        float away = Flat(spot - transform.position).magnitude;
        if (away > 2.5f || Mathf.Abs(Feet(owner).y - transform.position.y) > 1.5f) following = true;
        else if (following && (walker.Arrived || away < 0.3f)) following = false;

        if (following) walker.WalkTo(spot, Speed, settings.turnSpeed * tempo.Pace);
        else walker.Stand();
    }

    private void WalkHome()
    {
        Vector3 to = Feet(owner) - transform.position;
        bool close = Flat(to).magnitude < 1.8f + 0.5f * size.Value && Mathf.Abs(to.y) < 1.5f;
        bool stuck = stateTime > 1f && !walker.Reaches;
        if (close || stuck || stateTime > settings.walkBackTime) Enter(State.FlyingHome);
        else walker.WalkTo(Feet(owner), Speed * 1.4f, settings.turnSpeed * tempo.Pace);
    }

    // Through everything, faster and faster, so it always gets there
    private void FlyHome(float step)
    {
        Vector3 hand = toys.HandPosition;
        float left = Vector3.Distance(transform.position, hand), distance = (10f + 25f * stateTime) * step;
        if (left > distance + 0.2f) { transform.position = Vector3.MoveTowards(transform.position, hand, distance); return; }
        toys.ServerCameHome(this);
        NetworkObject.Despawn();
    }

    // Pushes them out of each other, but not into walls
    private void KeepApart(float step)
    {
        Vector3 push = Vector3.zero;
        foreach (ToySoldier other in all)
        {
            if (other == this || other.state.Value is State.Flying or State.FlyingHome) continue;
            Vector3 away = transform.position - other.transform.position;
            float room = 0.2f * (size.Value + other.size.Value);
            if (Mathf.Abs(away.y) > room * 2f || Flat(away).magnitude >= room) continue;
            Vector3 way = Flat(away).sqrMagnitude > 0.0001f ? Flat(away).normalized : Quaternion.Euler(0f, place, 0f) * Vector3.forward;
            push += way * (room - Flat(away).magnitude);
        }
        if (push == Vector3.zero) return;

        push = Vector3.ClampMagnitude(push * 8f, 2f) * step;
        float width = Radius * size.Value;
        if (!PlaceObjectEffect.TryHit(transform.position + Vector3.up * (EyeHeight * 0.5f * size.Value), push.normalized, push.magnitude + width, out _))
            walker.Shift(push);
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
        player.gameObject != owner.gameObject && !PlayerTeam.Allied(player, owner) && !player.Transformed && !player.GetComponent<Health>().IsDead && !PlayerDisguise.Fools(player, owner) &&
        Vector3.Distance(transform.position, player.transform.position) <= settings.huntRange;

    // Longer legs, but not that much faster
    private float Speed => settings.speed * Mathf.Pow(size.Value, 0.3f) * tempo.Pace;

    private static Vector3 Feet(Component player) => player.transform.position + Vector3.down * player.transform.lossyScale.y;
    private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

    // ---------------- Every client ----------------

    private SmoothSize shown;
    private PowerBeam tracer;
    private Vector3 lastPosition;
    private float steps, walking, tumbled, standing, sinceShot = 10f, home;

    public override void OnNetworkSpawn()
    {
        all.Add(this);
        shown.Set(size.Value);
        transform.localScale = Vector3.one * size.Value;
        lastPosition = transform.position;
        standing = state.Value == State.Flying ? 0f : 1f;

        if (IsOwner) return;
        var block = new MaterialPropertyBlock();
        block.SetColor(BaseColor, enemyColor);
        look.SetPropertyBlock(block);
    }

    private void Update()
    {
        if (!IsSpawned) return;
        float time = Time.deltaTime * tempo.Pace;
        shown.MoveTowards(size.Value);

        bool goingHome = state.Value == State.FlyingHome;
        home = Mathf.MoveTowards(home, goingHome ? 1f : 0f, time * 3f);
        transform.localScale = Vector3.one * (shown.Shown * Mathf.Lerp(1f, 0.35f, home));
        solid.enabled = !goingHome;

        float moved = Flat(transform.position - lastPosition).magnitude;
        lastPosition = transform.position;
        if (time <= 0f) return;
        sinceShot += time;

        if (goingHome || state.Value == State.Flying)
        {
            tumbled = Mathf.Repeat(tumbled + time * 900f, 360f);
            standing = 0f;
            model.localPosition = Vector3.zero;
            model.localRotation = Quaternion.Euler(tumbled, 0f, 0f);
            return;
        }

        // Lies on its back for a moment, then swings up onto its stand
        standing = Mathf.MoveTowards(standing, 1f, time / 0.5f);
        float lying = 1f - Mathf.SmoothStep(0f, 1f, standing * 2f - 1f);

        walking = Mathf.Lerp(walking, Mathf.Clamp01(moved / Time.deltaTime / 2f), 1f - Mathf.Exp(-12f * time));
        steps += moved / (stride * shown.Shown) * Mathf.PI;
        float recoil = Mathf.Clamp01(1f - sinceShot / 0.15f);
        model.localPosition = Vector3.up * (Mathf.Abs(Mathf.Sin(steps)) * 0.07f * walking + 0.06f * lying);
        model.localRotation = Quaternion.Euler(-88f * lying - 10f * recoil + 6f * walking, Mathf.Cos(steps) * 10f * walking, Mathf.Cos(steps) * 13f * walking);
    }

    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Unreliable)]
    private void ShotRpc(Vector3 end)
    {
        sinceShot = 0f;
        if (tracer == null) tracer = Instantiate(tracerPrefab);
        tracer.Fire(() => muzzle != null ? muzzle.position : end, end);
    }

    public override void OnNetworkDespawn()
    {
        all.Remove(this);
        if (tracer != null) Destroy(tracer.gameObject);
        if (state.Value == State.FlyingHome) return;
        if (NetworkManager.ShutdownInProgress || MatchManager.Instance == null || MatchManager.Instance.State.Value != MatchState.Running) return;
        Debris.Spawn(debris, look, IsOwner ? null : enemyColor);
    }
}
