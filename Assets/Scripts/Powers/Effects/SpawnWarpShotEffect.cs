using UnityEngine;

// Shoots the ball that teleports whoever it hits. Give its projectile a Warp Hit.
[CreateAssetMenu(menuName = "Game/Effects/Warp Shot")]
public class SpawnWarpShotEffect : PowerEffect
{
    public ProjectileData projectile;

    public override void ServerApply(PowerContext ctx)
    {
        SpawnProjectileEffect.MoveToHand(ctx);
        Projectile previous = ctx.net.LastProjectile;   // a thrown shuriken stays the one to teleport to
        SpawnProjectileEffect.Launch(projectile, ctx, 1f);
        ctx.net.LastProjectile = previous;
    }
}
