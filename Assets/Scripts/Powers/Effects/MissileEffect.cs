using UnityEngine;

// Turns the player into a missile: up into the sky, then down where they steer, and boom. The cooldown starts on landing.
[CreateAssetMenu(menuName = "Game/Effects/Missile")]
public class MissileEffect : PowerEffect
{
    [Tooltip("How far up it goes")]
    public float height = 30f;
    [Tooltip("Can't be used with a ceiling closer than this above the player")]
    public float minHeight = 8f;
    [Tooltip("The player's hop out of the crater")]
    public float hop = 5f;
    [Tooltip("Run where it lands, e.g. an Explosion and a Spawn Object")]
    public PowerEffect[] onLand;

    public override void ServerApply(PowerContext ctx)
    {
        if (!ctx.net.TryGetComponent(out PlayerMissile missile) || !missile.ServerStart(this, ctx.slot)) { ctx.cancelled = true; return; }
        ctx.cooldownLater = true;
        ctx.animateSlot = -1;   // there's no arm to see
    }
}
