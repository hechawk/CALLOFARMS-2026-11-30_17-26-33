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
        var obj = Instantiate(projectile.prefab, ctx.origin, Quaternion.LookRotation(ctx.aim));
        obj.Spawn();
        obj.GetComponent<Projectile>().ServerLaunch(projectile, ctx, Mathf.Lerp(unchargedSpeed, fullChargeSpeed, ctx.charge));   // copies what it needs from ctx
    }
}