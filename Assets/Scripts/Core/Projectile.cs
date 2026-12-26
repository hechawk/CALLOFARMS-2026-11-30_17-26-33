using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

public class Projectile : NetworkBehaviour
{
    ProjectileData data;
    PlayerNetwork ownerNet;
    ulong ownerId;
    NetworkObject ownerObject;

    Vector3 velocity;
    float age;
    float nextTick;
    int pierced;
    bool launched;
    bool stuck;
    float damage = 1f;

    // Which way the surface it stuck to faces; zero while flying
    public Vector3 StuckNormal { get; private set; }

    float expireAge;

    SizeModifiable size;   // optional
    float grownTo = 1f;
    float Size => size != null ? size.Shown : 1f;

    Tempo tempo;           // slowed or stopped in the air

    void Awake()
    {
        size = GetComponent<SizeModifiable>();
        tempo = GetComponent<Tempo>();
    }

    // Server only: the ones in the air
    public static readonly List<Projectile> Flying = new();
    public bool IsMagnetic => launched && !stuck && data.magnetic;
    public NetworkObject Thrower => ownerObject;

    readonly HashSet<Collider> alreadyHit = new();
    static readonly RaycastHit[] buffer = new RaycastHit[8];

    // Server only. Called by SpawnProjectile right after Spawn().
    public void ServerLaunch(ProjectileData projectileData, PowerContext ctx, float speedMultiplier = 1f)
    {
        if (!IsServer) return;

        data = projectileData;
        ownerNet = ctx.net;                         // copy what we need: ctx won't outlive this tick
        ownerId = ctx.ownerClientId;
        damage = ctx.damage;
        ownerObject = ctx.net.NetworkObject;
        velocity = ctx.aim.normalized * (data.speed * speedMultiplier);
        nextTick = data.tickInterval;
        expireAge = data.lifetime;
        launched = true;
        Flying.Add(this);
        ctx.net.LastProjectile = this;
    }

    public override void OnNetworkDespawn() => Flying.Remove(this);

    // Server only. Bends the flight towards a point; call it every physics step.
    public void ServerBendTowards(Vector3 point, float acceleration)
    {
        if (!IsServer || !IsMagnetic || tempo.Stopped) return;
        float speed = velocity.magnitude;
        Vector3 wanted = (point - transform.position).normalized * Mathf.Max(speed, 12f);   // also picks up a grenade lying on the ground
        acceleration *= Mathf.Max(1f, speed / 25f);   // fast ones have less time to turn
        velocity = Vector3.MoveTowards(velocity, wanted, acceleration * tempo.Pace * Time.fixedDeltaTime);
        if (data.gravityScale == 0f) velocity = velocity.normalized * speed;   // turns, without slowing down
    }

    void FixedUpdate()
    {
        if (!IsServer || !launched || tempo.Stopped) return;

        float dt = Time.fixedDeltaTime * tempo.Pace;
        age += dt;

        // Expiry
        if (age >= expireAge)
        {
            Run(data.onExpire, transform.position, null);
            Despawn();
            return;
        }

        // Lingering effects (fire patch, aura, etc.)
        if (data.onTick != null && data.onTick.Length > 0 && age >= nextTick)
        {
            nextTick += data.tickInterval;
            Run(data.onTick, transform.position, null);
        }

        if (stuck) return;
        if (data.bounce > 0f) MakeRoom();

        // Move, sweeping a sphere along the step so fast projectiles can't tunnel through things.
        velocity += Physics.gravity * (data.gravityScale * dt);
        Vector3 step = velocity * dt;
        float dist = step.magnitude;

        if (dist > 0f && TryGetHit(step / dist, dist, out var hit))
        {
            if (data.bounce > 0f && hit.collider.GetComponentInParent<Movement>() == null)
            {
                Bounce(step / dist, hit);
                return;
            }

            // If it was already touching the collider, Unity gives no hit point (it's zero)
            Vector3 point = hit.distance > 0f ? hit.point : transform.position;
            transform.position = point;
            alreadyHit.Add(hit.collider);

            Run(data.onImpact, point, hit.collider.gameObject, hit.normal);

            // Only sticks to scenery: it would be left floating when a player moved away
            if (data.stickOnImpact && Building.IsScenery(hit.collider))
            {
                stuck = true;
                StuckNormal = hit.normal;
                expireAge = age + data.stickTime;
                return;
            }

            if (pierced >= data.maxPierce) { Despawn(); return; }
            pierced++;
        }
        else
        {
            transform.position += step;
        }

        if (data.bounce > 0f) Tumble();
        else if (velocity.sqrMagnitude > 0.0001f)
            transform.rotation = Quaternion.LookRotation(velocity);
    }

    void Bounce(Vector3 direction, RaycastHit hit)
    {
        const float gap = 0.01f;
        Vector3 normal = hit.distance > 0f ? hit.normal : -direction;   // already touching: no real normal, so go back
        transform.position += direction * Mathf.Max(0f, hit.distance - gap);
        velocity = Vector3.Reflect(velocity, normal) * data.bounce;
        Tumble();
    }

    // One that grew against the floor or a wall is moved off it, or it would be stuck inside
    void MakeRoom()
    {
        float before = grownTo;
        grownTo = Size;
        if (grownTo <= before) return;

        float room = data.radius * grownTo + 0.01f;
        foreach (Vector3 way in Sides)
            if (Physics.Raycast(transform.position, way, out RaycastHit hit, room, data.hitMask, QueryTriggerInteraction.Ignore) && Building.IsScenery(hit.collider))
                transform.position -= way * (room - hit.distance);
    }

    static readonly Vector3[] Sides = { Vector3.down, Vector3.up, Vector3.left, Vector3.right, Vector3.back, Vector3.forward };

    void Tumble() => transform.Rotate(velocity.magnitude * 60f * tempo.Pace * Time.fixedDeltaTime, 0f, 0f);

    bool TryGetHit(Vector3 dir, float dist, out RaycastHit best)
    {
        int n = Physics.SphereCastNonAlloc(transform.position, data.radius * Size, dir, buffer, dist,
                                           data.hitMask, QueryTriggerInteraction.Ignore);
        best = default;
        float bestDist = float.MaxValue;
        bool found = false;

        for (int i = 0; i < n; i++)
        {
            var h = buffer[i];
            if (alreadyHit.Contains(h.collider)) continue;                          // piercing: don't re-hit
            if (h.collider.GetComponentInParent<NetworkObject>() == ownerObject) continue;   // don't hit the shooter
            if (StretchFist.IsOwn(h.collider, ownerNet)) continue;
            if (h.collider.TryGetComponent(out BubbleDome dome) && !dome.Blocks(transform.position, dir)) continue;   // flying out
            if (h.distance < bestDist) { bestDist = h.distance; best = h; found = true; }
        }
        return found;
    }

    // Builds a fresh context and runs a list of effects, same as a normal power would.
    void Run(PowerEffect[] effects, Vector3 point, GameObject target, Vector3 normal = default)
    {
        if (effects == null || effects.Length == 0) return;

        var ctx = new PowerContext
        {
            net = ownerNet,
            ownerClientId = ownerId,
            shot = true,
            damage = damage,
            origin = transform.position,
            point = point,
            from = transform.position - velocity.normalized * 3f,   // it's touching them by now, so go by where it flew in from
            normal = normal,
            size = size != null ? size.Current.Value : 1f,
            aim = velocity.sqrMagnitude > 0.0001f ? velocity.normalized : transform.forward
        };
        if (target != null) ctx.targets.Add(target);

        foreach (var e in effects)
        {
            e.ServerApply(ctx);
            if (ctx.cancelled) return;
        }
    }

    void Despawn()
    {
        launched = false;
        if (NetworkObject.IsSpawned) NetworkObject.Despawn();
    }
}