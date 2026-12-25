using UnityEngine;

// Calls all the player's toy soldiers back into the gun. Does nothing if none are out.
[CreateAssetMenu(menuName = "Game/Effects/Toy Return")]
public class ToyReturnEffect : PowerEffect
{
    public override void ServerApply(PowerContext ctx)
    {
        if (!ctx.net.TryGetComponent(out PlayerToys toys) || !toys.ServerCallBack()) ctx.cancelled = true;
    }
}
