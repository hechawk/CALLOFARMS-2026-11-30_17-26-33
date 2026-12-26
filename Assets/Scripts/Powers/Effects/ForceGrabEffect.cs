using UnityEngine;

// Lifts the enemy the player aims at and holds them in the air. Using it again throws them. See PlayerSaber.
// The cooldown starts when they're let go. Nothing happens with nobody in range.
[CreateAssetMenu(menuName = "Game/Effects/Force Grab")]
public class ForceGrabEffect : PowerEffect
{
    [Tooltip("At normal size")]
    public float range = 16f;
    [Tooltip("How far off the aim someone can be, in degrees")]
    [Range(0f, 90f)] public float angle = 12f;
    public float holdTime = 2f;
    [Tooltip("How far in front of the player they float")]
    public float holdDistance = 4.5f;
    public float speed = 14f;
    [Tooltip("Someone smaller than the player flies further, someone bigger less far")]
    public float throwSpeed = 18f;
    public float throwUp = 4f;

    public override void ServerApply(PowerContext ctx)
    {
        if (!ctx.net.TryGetComponent(out PlayerSaber saber)) { ctx.cancelled = true; return; }
        if (saber.ServerThrowHeld(ctx.aim)) return;
        saber.ServerGrab(this, ctx);
        ctx.cooldownLater = true;
    }
}
