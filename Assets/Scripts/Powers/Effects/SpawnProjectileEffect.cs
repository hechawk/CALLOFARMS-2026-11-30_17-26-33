using UnityEngine;

[CreateAssetMenu(menuName = "Game/Effects/Spawn projectile")]
public class SpawnProjectileEffect : PowerEffect
{
    public ProjectileData projectile;

    public override void ServerApply(PowerContext ctx)
    {
        var obj = Instantiate(projectile.prefab, ctx.origin, Quaternion.LookRotation(ctx.aim));
        obj.Spawn();
        obj.GetComponent<Projectile>().ServerLaunch(projectile, ctx);   // copies what it needs from ctx
    }
}