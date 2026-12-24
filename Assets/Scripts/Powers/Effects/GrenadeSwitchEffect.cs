using UnityEngine;

// Swaps the grenade in the hand for a different one at random
[CreateAssetMenu(menuName = "Game/Effects/Grenade Switch")]
public class GrenadeSwitchEffect : PowerEffect
{
    public override void ServerApply(PowerContext ctx)
    {
        if (!ctx.net.TryGetComponent(out PlayerGrenades held) || !held.ServerSwitch()) { ctx.cancelled = true; return; }
        ctx.animateSlot = -1;   // PlayerGrenades shows them pulling out the new one
    }
}
