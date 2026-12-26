using UnityEngine;

[CreateAssetMenu(menuName = "Game/Effects/Ray target")]
public class RaycastEffect : PowerEffect
{
    public float range = 100f;
    [Tooltip("0 = a thin ray. Higher = a thicker sweep that is easier to hit with, e.g. 0.25 for melee.")]
    [Min(0f)] public float radius = 0f;
    public LayerMask hitMask;

    public override void ServerApply(PowerContext ctx)
    {
        ctx.targets.Clear();
        bool found = Cast(ctx.net, ctx.origin, ctx.aim, range, radius, hitMask, out RaycastHit hit);
        if (found)
        {
            ctx.point = hit.point;
            ctx.normal = hit.normal;
            ctx.targets.Add(hit.collider.gameObject);
        }
        else
        {
            ctx.point = ctx.origin + ctx.aim * range;
            ctx.normal = Vector3.zero;
        }
    }

    public static bool Cast(PlayerNetwork shooter, Vector3 from, Vector3 way, float distance, float radius, LayerMask hitMask, out RaycastHit hit)
    {
        bool found = radius > 0f
            ? Physics.SphereCast(from, radius, way, out hit, distance, hitMask, QueryTriggerInteraction.Ignore)
            : Physics.Raycast(from, way, out hit, distance, hitMask);
        if (!found || !StretchFist.IsOwn(hit.collider, shooter)) return found;

        // Past the player's own stretched arm: from inside it, a cast doesn't see it again
        float passed = hit.distance + 0.02f;
        return passed < distance && Cast(shooter, from + way * passed, way, distance - passed, radius, hitMask, out hit);
    }
}