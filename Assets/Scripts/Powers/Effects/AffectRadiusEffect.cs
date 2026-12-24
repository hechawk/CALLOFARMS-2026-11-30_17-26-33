using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Game/Effects/Affect Radius")]
public class AffectRadiusEffect : PowerEffect
{
    public float radius = 5f;
    public LayerMask layerMask;

    public override void ServerApply(PowerContext ctx)
    {
        ctx.from = ctx.point;
        Collider[] hitColliders = Physics.OverlapSphere(ctx.point, radius, layerMask);

        foreach (Collider hit in hitColliders)
        {
            ctx.targets.Add(hit.gameObject);
        }
    }
}