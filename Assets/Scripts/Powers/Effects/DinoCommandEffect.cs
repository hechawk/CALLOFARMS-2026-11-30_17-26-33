using UnityEngine;

// Sends the player's dino after enemies, or calls it back if it's already hunting. Does nothing without a dino.
[CreateAssetMenu(menuName = "Game/Effects/Dino Command")]
public class DinoCommandEffect : PowerEffect
{
    public override void ServerApply(PowerContext ctx)
    {
        if (!ctx.net.TryGetComponent(out PlayerDino dino) || !dino.ServerCommand()) ctx.cancelled = true;
    }
}
