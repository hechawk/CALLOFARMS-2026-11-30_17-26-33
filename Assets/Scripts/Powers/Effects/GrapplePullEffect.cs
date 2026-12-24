using UnityEngine;

// On a hooked player: pulls them in. Otherwise takes the hook back.
// With no hook out, the power does nothing and costs nothing.
[CreateAssetMenu(menuName = "Game/Effects/Grapple Pull")]
public class GrapplePullEffect : PowerEffect
{
    public override void ServerApply(PowerContext ctx)
    {
        if (ctx.net.Hook == null || !ctx.net.Hook.ServerPullTargetOrReturn()) ctx.cancelled = true;
    }
}
