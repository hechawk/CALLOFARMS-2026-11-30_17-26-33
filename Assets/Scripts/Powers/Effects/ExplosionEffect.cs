using System.Collections.Generic;
using UnityEngine;

// Damages, throws and/or resizes everyone around the point that was hit. Walls protect from it, and so does a shield facing it.
// This is only what it does: add a Spawn Object for how it looks.
[CreateAssetMenu(menuName = "Game/Effects/Explosion")]
public class ExplosionEffect : PowerEffect
{
    public float radius = 5f;
    [Tooltip("Off = nothing happens to the player who used it")]
    public bool affectsSelf = true;

    [Header("Damage")]
    public float damage = 70f;
    [Tooltip("At the edge of the radius")]
    public float edgeDamage = 15f;
    [Tooltip("How much of the damage the player who used it takes")]
    [Range(0f, 1f)] public float selfDamage = 1f;

    [Header("Speed people are thrown at, 0 = not thrown")]
    public float knockBack = 9f;
    public float knockUp = 6f;
    [Tooltip("How much of that is left at the edge")]
    [Range(0f, 1f)] public float edgeKnock = 0.4f;

    [Header("Size, 0 = no change")]
    public float sizeChange = 0f;
    public float minScale = 0.3f;
    public float maxScale = 2f;

    private static readonly Collider[] near = new Collider[64];
    private static readonly RaycastHit[] hits = new RaycastHit[16];

    public override void ServerApply(PowerContext ctx)
    {
        var seen = new HashSet<GameObject>();
        bool hitSomeone = false;

        // Just off the surface it hit: a ray starting inside a roof or wall would go straight through it
        Vector3 centre = ctx.point + ctx.normal * 0.05f;

        float radius = this.radius * ctx.size;
        if (sizeChange != 0f) ResizeThings(ctx.point, centre, radius);

        int count = Physics.OverlapSphereNonAlloc(ctx.point, radius, near, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Collider body = near[i];
            var target = body.GetComponentInParent<IDamageable>() as Component;
            if (target == null || !seen.Add(target.gameObject) || !IsExposed(centre, body, target.transform)) continue;

            bool isSelf = ctx.net != null && target.gameObject == ctx.net.gameObject;
            if (isSelf && !affectsSelf) continue;
            float closeness = 1f - Mathf.Clamp01(Vector3.Distance(ctx.point, body.ClosestPoint(ctx.point)) / radius);
            if (Affect(ctx, target, closeness, isSelf) && !isSelf) hitSomeone = true;
        }

        if (hitSomeone && ctx.net != null) ctx.net.BroadcastEvent(PlayerEvent.Hit, ctx.point);
    }

    private bool Affect(PowerContext ctx, Component target, float closeness, bool isSelf)
    {
        // Any blast pops a bubble, which takes all of it. One that only changes sizes does that to the bubble.
        Bubble bubble = target.TryGetComponent(out Health health) ? health.ServerBubble : target as Bubble;
        if (bubble != null)
        {
            if (sizeChange != 0f && damage <= 0f) bubble.ServerChangeScale(NewSize);
            else bubble.ServerPop();
            return true;
        }

        // Check first: the damage can break the shield, which still protects from this one
        bool shielded = target.TryGetComponent(out PlayerShield shield) && shield.ServerCovers(ctx.point);
        bool affected = false;

        int amount = Mathf.RoundToInt(Mathf.Lerp(edgeDamage, damage, closeness) * (isSelf ? selfDamage : 1f));
        if (amount > 0)
            affected = ((IDamageable)target).ServerTakeDamage(new DamageInfo
            {
                amount = amount,
                attackerClientId = ctx.ownerClientId,
                hitPoint = ctx.point,
                from = ctx.point
            });

        if (sizeChange != 0f)
        {
            if (shielded) shield.ServerAbsorbResize(ctx.point, NewSize);
            else if (target.TryGetComponent(out ISizeChangeable size)) { size.ServerChangeScale(NewSize); affected = true; }
        }

        // An attack doesn't throw allies around either, but a harmless one bounces everybody
        bool spared = damage > 0f && PlayerTeam.IsFriendly(ctx.ownerClientId, target);
        if (!shielded && !spared && (knockBack > 0f || knockUp > 0f) && target.TryGetComponent(out Movement movement) && !movement.Transformed)
        {
            // A direct hit pushes them the way it was flying, otherwise it's away from the blast
            bool direct = ctx.targets.Exists(t => t != null && t.transform.IsChildOf(target.transform));
            Vector3 away = direct ? ctx.aim : target.transform.position - ctx.point;
            away.y = 0f;
            if (direct) away.Normalize();
            float force = Mathf.Lerp(edgeKnock, 1f, closeness);
            movement.ServerLaunch((Vector3.ClampMagnitude(away, 1f) * knockBack + Vector3.up * knockUp) * force);   // straight up if it's right underneath
            affected = true;
        }
        return affected;
    }

    private SizeInfo NewSize => new() { sizeStep = sizeChange, minSize = minScale, maxSize = maxScale };

    // What can't be damaged but does have a size: buildings, and things in the air
    private void ResizeThings(Vector3 point, Vector3 centre, float radius)
    {
        var done = new HashSet<ISizeChangeable>();
        int count = Physics.OverlapSphereNonAlloc(point, radius, near, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            var thing = near[i].GetComponentInParent<ISizeChangeable>();
            if (thing == null || done.Contains(thing) || near[i].GetComponentInParent<IDamageable>() != null) continue;
            if (IsExposed(centre, near[i], ((Component)thing).transform)) done.Add(thing);
        }
        foreach (SizeModifiable loose in SizeModifiable.Loose)
            if (Vector3.Distance(loose.transform.position, point) <= radius && !IsBlocked(centre, loose.transform.position, loose.transform)) done.Add(loose);
        foreach (ISizeChangeable thing in done) thing.ServerChangeScale(NewSize);
    }

    // Reaching the head, the middle or the feet is enough
    private static bool IsExposed(Vector3 from, Collider body, Transform target)
    {
        Bounds b = body.bounds;
        for (int i = -1; i <= 1; i++)
            if (!IsBlocked(from, b.center + Vector3.up * (b.extents.y * 0.8f * i), target)) return true;
        return false;
    }

    // Players, toy soldiers and projectiles don't protect whoever is behind them
    private static bool IsBlocked(Vector3 from, Vector3 to, Transform target)
    {
        Vector3 way = to - from;
        int count = Physics.RaycastNonAlloc(from, way.normalized, hits, way.magnitude, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Collider c = hits[i].collider;
            if (c.transform.IsChildOf(target) || c.GetComponentInParent<Movement>() != null || c.GetComponentInParent<Projectile>() != null || c.GetComponentInParent<ToySoldier>() != null) continue;
            return true;
        }
        return false;
    }
}
