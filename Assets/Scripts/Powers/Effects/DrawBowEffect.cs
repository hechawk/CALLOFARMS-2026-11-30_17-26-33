using UnityEngine;

// Pulls the string of a bow for as long as the button is held, for a Bow Shot to use. Letting go puts it back.
// Use it on a power with the Hold trigger and a short cooldown. See PlayerBow.
[CreateAssetMenu(menuName = "Game/Effects/Draw Bow")]
public class DrawBowEffect : PowerEffect
{
    [Tooltip("Seconds until it's pulled all the way")]
    [Min(0.05f)] public float drawTime = 0.9f;
    [Tooltip("Walking speed meanwhile. 1 = normal")]
    [Range(0.1f, 1f)] public float walkSpeed = 0.65f;

    public override void ServerApply(PowerContext ctx)
    {
        ctx.animateSlot = -1;   // PlayerBow poses the arms
        if (!ctx.net.GetComponent<PlayerBow>().ServerDraw(this, ctx.slot)) ctx.cancelled = true;
    }
}
