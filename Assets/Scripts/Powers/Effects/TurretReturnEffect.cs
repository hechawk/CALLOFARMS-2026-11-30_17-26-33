using UnityEngine;

// Calls the player's turret back to their hand, from anywhere. Does nothing if it isn't out.
[CreateAssetMenu(menuName = "Game/Effects/Turret Return")]
public class TurretReturnEffect : PowerEffect
{
    public override void ServerApply(PowerContext ctx)
    {
        if (!ctx.net.TryGetComponent(out PlayerTurret turret) || !turret.ServerCallBack()) ctx.cancelled = true;
    }
}
