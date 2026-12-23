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
        bool found = radius > 0f
            ? Physics.SphereCast(ctx.origin, radius, ctx.aim, out var hit, range, hitMask, QueryTriggerInteraction.Ignore)
            : Physics.Raycast(ctx.origin, ctx.aim, out hit, range, hitMask);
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
}