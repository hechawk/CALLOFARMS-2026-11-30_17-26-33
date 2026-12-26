using UnityEngine;

// Stops bullets, lasers and projectiles from the front for as long as the button is held. Never breaks, but melee and explosions get through.
// Use it on a power with the Hold trigger and a short cooldown. See PlayerSaber.
[CreateAssetMenu(menuName = "Game/Effects/Saber Block")]
public class SaberBlockEffect : PowerEffect
{
    [Tooltip("How far to each side of the aim it covers, in degrees")]
    [Range(0f, 180f)] public float coverAngle = 60f;
    [Tooltip("Walking speed while blocking. 1 = normal")]
    [Range(0.1f, 1f)] public float walkSpeed = 0.7f;

    public override void ServerApply(PowerContext ctx)
    {
        if (!ctx.net.TryGetComponent(out PlayerSaber saber) || !saber.ServerBlock(this, ctx.slot)) ctx.cancelled = true;
    }
}
