using UnityEngine;

[CreateAssetMenu(menuName = "Game/Effects/Spawn projectile")]
public class SpawnProjectileEffect : PowerEffect
{
    public ProjectileData projectile;

    [Header("Speed multiplier for powers that charge")]
    public float unchargedSpeed = 1f;
    public float fullChargeSpeed = 1f;

    public override void ServerApply(PowerContext ctx)
    {
        Launch(projectile, ctx, Mathf.Lerp(unchargedSpeed, fullChargeSpeed, ctx.charge));
    }

    public static void Launch(ProjectileData projectile, PowerContext ctx, float speedMultiplier)
    {
        var obj = Instantiate(projectile.prefab, ctx.origin, Quaternion.LookRotation(ctx.aim));
        if (projectile.thrownAtPlayerSize && obj.TryGetComponent(out SizeModifiable size)) size.ServerStartAt(ctx.UserSize);
        obj.Spawn();
        obj.GetComponent<Projectile>().ServerLaunch(projectile, ctx, speedMultiplier);   // copies what it needs from ctx
    }
}