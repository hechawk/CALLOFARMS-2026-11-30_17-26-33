using UnityEngine;

// Tells the player's hawk to dive at enemies, starting with the one they aim at. From the hand it takes off for it.
// Does nothing if there's nobody to attack.
[CreateAssetMenu(menuName = "Game/Effects/Hawk Attack")]
public class HawkAttackEffect : PowerEffect
{
    public override void ServerApply(PowerContext ctx)
    {
        if (!ctx.net.TryGetComponent(out PlayerHawk hawk) || !hawk.ServerAttack(ctx)) ctx.cancelled = true;
    }
}
