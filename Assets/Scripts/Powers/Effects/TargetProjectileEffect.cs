using UnityEngine;

// Points the effects after it at the last projectile this player threw, e.g. put it before a Teleport.
// With no projectile out, the power does nothing and costs nothing.
[CreateAssetMenu(menuName = "Game/Effects/Target Last Projectile")]
public class TargetProjectileEffect : PowerEffect
{
    public override void ServerApply(PowerContext ctx)
    {
        Projectile projectile = ctx.net != null ? ctx.net.LastProjectile : null;
        if (projectile == null) { ctx.cancelled = true; return; }

        ctx.point = projectile.transform.position;
        ctx.normal = projectile.StuckNormal;
    }
}
