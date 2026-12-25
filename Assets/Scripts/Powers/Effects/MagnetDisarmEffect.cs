using UnityEngine;

// Pulls whatever enemies in front are holding out of their hands for a while. Enemy projectiles curve towards the player too.
[CreateAssetMenu(menuName = "Game/Effects/Magnet Disarm")]
public class MagnetDisarmEffect : PowerEffect
{
    public float range = 12f;
    [Tooltip("How far off the aim someone can be, in degrees")]
    [Range(0f, 180f)] public float angle = 40f;
    [Tooltip("Seconds until they get it back")]
    public float time = 3f;

    [Header("Projectiles")]
    [Tooltip("Seconds they are attracted for")]
    public float attractTime = 2f;
    public float attractRange = 12f;
    [Tooltip("How sharply they turn")]
    public float attractStrength = 90f;

    public override void ServerApply(PowerContext ctx)
    {
        if (!ctx.net.TryGetComponent(out PlayerMagnet magnet)) { ctx.cancelled = true; return; }
        magnet.ServerAttract(attractTime, attractRange, attractStrength);

        bool tookSomething = false;
        foreach (Movement enemy in PlayerMagnet.FindEnemies(ctx, range, angle))
            tookSomething |= enemy.GetComponent<PlayerDisarm>().ServerTake(ctx.net, ctx.hand, time);
        if (tookSomething) ctx.net.BroadcastEvent(PlayerEvent.Hit, ctx.point);   // hit marker
    }
}
