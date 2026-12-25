using System.Collections.Generic;
using UnityEngine;

// Drags every enemy around the player towards them. With nobody in range there's no cooldown.
[CreateAssetMenu(menuName = "Game/Effects/Magnet Pull")]
public class MagnetPullEffect : PowerEffect
{
    public float range = 15f;
    public float speed = 20f;
    [Tooltip("Longest it can take, in seconds")]
    public float time = 1f;
    [Tooltip("How far away they stop")]
    public float gap = 1.8f;

    public override void ServerApply(PowerContext ctx)
    {
        if (!ctx.net.TryGetComponent(out PlayerMagnet magnet)) { ctx.cancelled = true; return; }

        List<Movement> enemies = PlayerMagnet.FindEnemies(ctx, range, 180f);
        if (enemies.Count == 0) { ctx.cooldownLater = true; return; }   // and it never starts

        magnet.ServerPull(this, enemies);
        ctx.net.BroadcastEvent(PlayerEvent.Hit, ctx.point);   // hit marker
    }
}
