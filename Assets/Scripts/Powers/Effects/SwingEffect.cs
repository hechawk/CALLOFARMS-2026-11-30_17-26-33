using System.Collections.Generic;
using UnityEngine;

// A wide melee hit: everyone in front, not only whoever is in the middle. Bigger players reach further and hit harder.
[CreateAssetMenu(menuName = "Game/Effects/Swing")]
public class SwingEffect : PowerEffect
{
    [Header("At normal size")]
    public float damage = 40f;
    public float range = 3f;
    [Tooltip("How far to each side it reaches, in degrees")]
    [Range(0f, 180f)] public float angle = 55f;
    [Tooltip("The Lightsaber's own swing: not while it's thrown or blocking")]
    public bool needsSaber;

    private static readonly Collider[] near = new Collider[64];

    public override void ServerApply(PowerContext ctx)
    {
        if (needsSaber && !(ctx.net.TryGetComponent(out PlayerSaber saber) && saber.InHand && !saber.ServerBlocking)) { ctx.cancelled = true; return; }

        float size = ctx.UserSize, reach = range * size;
        var hit = new HashSet<IDamageable>();
        int count = Physics.OverlapSphereNonAlloc(ctx.origin, reach, near, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Collider other = near[i];
            var target = other.GetComponentInParent<IDamageable>();
            if (target == null || other.transform.IsChildOf(ctx.net.transform) || hit.Contains(target)) continue;

            Vector3 point = other.bounds.ClosestPoint(ctx.origin + ctx.aim * (reach * 0.5f)), to = point - ctx.origin;
            if (to.magnitude > 0.7f * size && Vector3.Angle(to, ctx.aim) > angle) continue;
            if (!IsClear(ctx.origin, point, other)) continue;
            hit.Add(target);
        }

        bool dealt = false;
        foreach (IDamageable target in hit)
            dealt |= target.ServerTakeDamage(new DamageInfo
            {
                amount = Mathf.Max(1, Mathf.RoundToInt(damage * size)),
                attackerClientId = ctx.ownerClientId,
                hitPoint = ctx.origin + ctx.aim,
                from = ctx.from
            });
        if (dealt) ctx.net.BroadcastEvent(PlayerEvent.Hit, ctx.point);   // hit marker
    }

    // Only walls and the like are in the way
    public static bool IsClear(Vector3 from, Vector3 to, Collider target) =>
        !Physics.Linecast(from, to, out RaycastHit wall, ~((1 << 6) | (1 << 2)), QueryTriggerInteraction.Ignore)
        || wall.collider == target || wall.collider.GetComponentInParent<IDamageable>() != null;
}
