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

    readonly HashSet<Collider> alreadyHit = new();
    static readonly RaycastHit[] buffer = new RaycastHit[8];

    // Server only. Called by SpawnProjectile right after Spawn().
    public void ServerLaunch(ProjectileData projectileData, PowerContext ctx)
    {
        if (!IsServer) return;

        data = projectileData;
        ownerNet = ctx.net;                         // copy what we need: ctx won't outlive this tick
        ownerId = ctx.ownerClientId;
        ownerObject = ctx.net.NetworkObject;
        velocity = ctx.aim.normalized * data.speed;
        nextTick = data.tickInterval;
        launched = true;
    }

    void FixedUpdate()
    {
        if (!IsServer || !launched) return;

        float dt = Time.fixedDeltaTime;
        age += dt;

        // Expiry
        if (age >= data.lifetime)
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

        // Move, sweeping a sphere along the step so fast projectiles can't tunnel through things.
        velocity += Physics.gravity * (data.gravityScale * dt);
        Vector3 step = velocity * dt;
        float dist = step.magnitude;

        if (dist > 0f && TryGetHit(step / dist, dist, out var hit))
        {
            transform.position = hit.point;
            alreadyHit.Add(hit.collider);

            Run(data.onImpact, hit.point, hit.collider.gameObject);

            if (pierced >= data.maxPierce) { Despawn(); return; }
            pierced++;
        }
        else
        {
            transform.position += step;
        }

        if (velocity.sqrMagnitude > 0.0001f)
            transform.rotation = Quaternion.LookRotation(velocity);
    }

    bool TryGetHit(Vector3 dir, float dist, out RaycastHit best)
    {
        int n = Physics.SphereCastNonAlloc(transform.position, data.radius, dir, buffer, dist,
                                           data.hitMask, QueryTriggerInteraction.Ignore);
        best = default;
        float bestDist = float.MaxValue;
        bool found = false;

        for (int i = 0; i < n; i++)
        {
            var h = buffer[i];
            if (alreadyHit.Contains(h.collider)) continue;                          // piercing: don't re-hit
            if (h.collider.GetComponentInParent<NetworkObject>() == ownerObject) continue;   // don't hit the shooter
            if (h.distance < bestDist) { bestDist = h.distance; best = h; found = true; }
        }
        return found;
    }

    // Builds a fresh context and runs a list of effects, same as a normal power would.
    void Run(PowerEffect[] effects, Vector3 point, GameObject target)
    {
        if (effects == null || effects.Length == 0) return;

        var ctx = new PowerContext
        {
            net = ownerNet,
            ownerClientId = ownerId,
            origin = transform.position,
            point = point,
            aim = velocity.sqrMagnitude > 0.0001f ? velocity.normalized : transform.forward
        };
        if (target != null) ctx.targets.Add(target);

        foreach (var e in effects) e.ServerApply(ctx);
    }

    void Despawn()
    {
        launched = false;
        if (NetworkObject.IsSpawned) NetworkObject.Despawn();
    }
}