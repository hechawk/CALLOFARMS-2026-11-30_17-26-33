using UnityEngine;

// Sprays paint on the screens of enemies in front of the user. For a Hold power with a short cooldown, which uses it again and again.
// See PlayerPaint and PaintView.
[CreateAssetMenu(menuName = "Game/Effects/Spraycan")]
public class SpraycanEffect : PowerEffect
{
    [Tooltip("At normal size. Bigger players reach further.")]
    public float range = 6f;
    [Tooltip("How far to each side it reaches, in degrees")]
    [Range(1f, 60f)] public float angle = 13f;
    [Tooltip("Part of the screen covered by every use. The most is 0.7.")]
    [Range(0f, 0.7f)] public float amount = 0.045f;

    [Header("The can")]
    [Tooltip("Uses until it's empty. With a cooldown of 0.1 that's 10 a second.")]
    [Min(1)] public int usesInCan = 30;
    [Tooltip("Seconds to fill up. It does that by itself when it isn't used; an empty one has to fill up all the way first.")]
    public float refillTime = 3f;

    public override void ServerApply(PowerContext ctx)
    {
        var painter = ctx.net.GetComponent<PlayerPaint>();
        float size = ctx.UserSize;
        ctx.animateSlot = -1;   // the can just stays up in the hand
        foreach (Movement enemy in PlayerMagnet.FindEnemies(ctx, range * size, angle))
            if (enemy.GetComponent<PlayerPaint>().ServerPaint(painter, amount * size, ctx.from)) painter.ServerMarkHit(enemy.transform.position);

        if (!painter.ServerSpray(usesInCan, refillTime)) return;
        ctx.cooldownLater = true;
        ctx.net.GetComponent<PowerController>().ServerStartCooldown(ctx.slot, refillTime);
    }
}
