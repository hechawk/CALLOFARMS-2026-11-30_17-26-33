using UnityEngine;

// Throws the can. The hand's other power has to wait until it's back too. Turn on Item Leaves Hand for the power.
[CreateAssetMenu(menuName = "Game/Effects/Spraycan Throw")]
public class SpraycanThrowEffect : SpawnProjectileEffect
{
    [Tooltip("Seconds the other power waits. Make it the same as this power's cooldown.")]
    public float backAfter = 12f;

    public override void ServerApply(PowerContext ctx)
    {
        base.ServerApply(ctx);
        if (!ctx.cancelled) ctx.net.GetComponent<PowerController>().ServerStartCooldown(ctx.slot ^ 1, backAfter);
    }
}
