using UnityEngine;

[CreateAssetMenu(menuName = "Game/Effects/Ray target")]
public class RaycastEffect : PowerEffect
{
    public float range = 100f;
    public LayerMask hitMask;

    public override void ServerApply(PowerContext ctx)
    {
        ctx.targets.Clear();
        if (Physics.Raycast(ctx.origin, ctx.aim, out var hit, range, hitMask))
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