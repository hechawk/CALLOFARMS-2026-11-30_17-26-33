using UnityEngine;

// Shoots one or more arrows. The further the string is pulled, the faster they fly and the more they hurt.
[CreateAssetMenu(menuName = "Game/Effects/Bow Shot")]
public class BowShotEffect : PowerEffect
{
    [Tooltip("Its own damage and speed are for a string that's pulled all the way")]
    public ProjectileData arrow;
    [Range(1, 15)] public int arrows = 1;
    [Tooltip("Degrees between them, next to each other")]
    public float spread = 4f;
    [Tooltip("Each arrow's part of the damage. 1 = all of it")]
    [Range(0f, 1f)] public float damageEach = 1f;
    [Tooltip("At least as strong as with the string pulled this far, 0 to 1. For shooting without pulling it first.")]
    [Range(0f, 1f)] public float leastDraw = 0f;

    [Header("With the string not pulled at all, as a part of the full amount")]
    [Range(0f, 1f)] public float weakDamage = 0.25f;
    [Range(0.05f, 1f)] public float weakSpeed = 0.35f;

    [Tooltip("Seconds until the next arrow is on the string")]
    public float nextArrow = 0.5f;

    public override void ServerApply(PowerContext ctx)
    {
        ctx.animateSlot = -1;   // PlayerBow poses the arms
        float draw = ctx.net.GetComponent<PlayerBow>().ServerRelease(nextArrow);
        if (draw < 0f) { ctx.cancelled = true; return; }

        draw = Mathf.Max(draw, leastDraw);
        ctx.damage = Mathf.Lerp(weakDamage, 1f, draw) * damageEach;
        float speed = Mathf.Lerp(weakSpeed, 1f, draw);
        Vector3 aim = ctx.aim, up = Vector3.Cross(aim, Vector3.Cross(Vector3.up, aim));
        for (int i = 0; i < arrows; i++)
        {
            ctx.aim = Quaternion.AngleAxis((i - (arrows - 1) * 0.5f) * spread, up) * aim;
            SpawnProjectileEffect.Launch(arrow, ctx, speed);
        }
        ctx.aim = aim;
    }
}
