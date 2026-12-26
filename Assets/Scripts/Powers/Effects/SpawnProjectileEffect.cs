using UnityEngine;

[CreateAssetMenu(menuName = "Game/Effects/Spawn projectile")]
public class SpawnProjectileEffect : PowerEffect
{
    public ProjectileData projectile;
    [Tooltip("Starts beside the head, where the hand is, instead of between the eyes")]
    public bool fromHand;

    [Header("Speed multiplier for powers that charge")]
    public float unchargedSpeed = 1f;
    public float fullChargeSpeed = 1f;

    public override void ServerApply(PowerContext ctx)
    {
        if (fromHand) MoveToHand(ctx);
        Launch(projectile, ctx, Mathf.Lerp(unchargedSpeed, fullChargeSpeed, ctx.charge));
    }

    // It still goes to where the crosshair is. Not with a wall in between.
    public static void MoveToHand(PowerContext ctx)
    {
        const float MeetsAim = 15f;   // metres away
        float size = ctx.UserSize;
        Vector3 side = Vector3.Cross(Vector3.up, ctx.aim).normalized * (ctx.slot < 2 ? -0.25f : 0.25f);
        Vector3 to = (side + Vector3.down * 0.2f + ctx.aim * 0.8f) * size;
        if (PlaceObjectEffect.TryHit(ctx.origin, to.normalized, to.magnitude + 0.3f * size, out _)) return;
        ctx.aim = (ctx.aim * MeetsAim - to).normalized;
        ctx.origin += to;
    }

    public static void Launch(ProjectileData projectile, PowerContext ctx, float speedMultiplier)
    {
        var obj = Instantiate(projectile.prefab, ctx.origin, Quaternion.LookRotation(ctx.aim));
        if (projectile.thrownAtPlayerSize && obj.TryGetComponent(out SizeModifiable size)) size.ServerStartAt(ctx.UserSize * ctx.size);
        obj.Spawn();
        obj.GetComponent<Projectile>().ServerLaunch(projectile, ctx, speedMultiplier);   // copies what it needs from ctx
    }
}