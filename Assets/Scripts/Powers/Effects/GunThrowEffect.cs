using UnityEngine;

// Shoots a random gun, which can then be picked up. See FoundGun and PlayerFoundGuns.
[CreateAssetMenu(menuName = "Game/Effects/Gun Throw")]
public class GunThrowEffect : PowerEffect
{
    [Tooltip("One of these at random. Each needs a gun and ammo.")]
    public Power[] guns;
    public FoundGun prefab;
    public float speed = 24f;
    [Tooltip("For whoever it hits")]
    public DamageEffect damage;
    [Tooltip("One player's guns lying around. Another one removes the oldest.")]
    [Min(1)] public int most = 3;

    public override void ServerApply(PowerContext ctx)
    {
        FoundGun oldest = null;
        int count = 0;
        foreach (FoundGun g in FoundGun.All)
        {
            if (g.Thrower != ctx.net) continue;
            if (oldest == null) oldest = g;
            count++;
        }
        if (count >= most) oldest.NetworkObject.Despawn();

        SpawnProjectileEffect.MoveToHand(ctx);
        int index = Random.Range(0, guns.Length);
        FoundGun.ServerSpawn(this, index, guns[index].magazineSize, ctx.UserSize, ctx.net, ctx.origin, (ctx.aim + Vector3.up * 0.05f).normalized * speed, true);
    }
}
