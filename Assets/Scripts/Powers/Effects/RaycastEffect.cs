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
        bool found = Cast(ctx, ctx.origin, range, out RaycastHit hit);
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

    private bool Cast(PowerContext ctx, Vector3 from, float distance, out RaycastHit hit)
    {
        bool found = radius > 0f
            ? Physics.SphereCast(from, radius, ctx.aim, out hit, distance, hitMask, QueryTriggerInteraction.Ignore)
            : Physics.Raycast(from, ctx.aim, out hit, distance, hitMask);
        if (!found || !StretchFist.IsOwn(hit.collider, ctx.net)) return found;

        // Past the player's own stretched arm: from inside it, a cast doesn't see it again
        float passed = hit.distance + 0.02f;
        return passed < distance && Cast(ctx, from + ctx.aim * passed, distance - passed, out hit);
    }
}