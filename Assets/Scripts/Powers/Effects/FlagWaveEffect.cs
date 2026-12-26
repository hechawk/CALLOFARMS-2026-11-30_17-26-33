using UnityEngine;

// Nobody can hurt the user for as long as they hold the button and wave. The other arm can't do anything meanwhile.
// Use it on a power with the Hold trigger and a short cooldown. See PlayerFlag.
[CreateAssetMenu(menuName = "Game/Effects/Flag Wave")]
public class FlagWaveEffect : PowerEffect
{
    [Tooltip("The longest it can be kept up")]
    [Min(0.1f)] public float seconds = 4f;
    [Tooltip("Seconds to wait after waving. The power's own cooldown is only the time between two checks.")]
    public float cooldown = 10f;

    public override void ServerApply(PowerContext ctx)
    {
        if (!ctx.net.GetComponent<PlayerFlag>().ServerWave(this, ctx.slot)) ctx.cancelled = true;
    }
}
