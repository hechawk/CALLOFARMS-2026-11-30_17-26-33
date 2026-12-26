using UnityEngine;

// Covers the screens of nearby enemies with ads. With nobody in range there's no cooldown. See PlayerAds and AdsView.
[CreateAssetMenu(menuName = "Game/Effects/Pop-Up Ads")]
public class PopUpAdsEffect : PowerEffect
{
    [Tooltip("At normal size. Bigger players reach further. Doesn't go through walls.")]
    public float range = 15f;
    [Tooltip("Ads at once. Each one is closed with a left click.")]
    [Range(1, 12)] public int count = 10;
    [Tooltip("Seconds until the ones that weren't closed go away")]
    public float time = 5f;

    public override void ServerApply(PowerContext ctx)
    {
        float adSize = Mathf.Clamp(Mathf.Lerp(1f, ctx.UserSize, 0.5f), 0.6f, 1.7f);
        PlayerAds.ServerHitNearby(ctx, range, ads => ads.ServerCover(count, adSize, time));
    }
}
