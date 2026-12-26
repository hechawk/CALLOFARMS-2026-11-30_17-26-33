using UnityEngine;

// Makes the HUD of nearby enemies useless for a while and takes away their Scope marks. With nobody in range there's no cooldown. See PlayerAds.
[CreateAssetMenu(menuName = "Game/Effects/Jam HUD")]
public class JamHudEffect : PowerEffect
{
    [Tooltip("At normal size. Bigger players reach further. Doesn't go through walls.")]
    public float range = 15f;
    [Tooltip("Seconds")]
    public float time = 6f;

    public override void ServerApply(PowerContext ctx)
    {
        PlayerAds.ServerHitNearby(ctx, range, ads => ads.ServerJam(time));
    }
}
