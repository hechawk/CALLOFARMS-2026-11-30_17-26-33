using UnityEngine;

// Whistles the player's dog back to them. Does nothing if it isn't loose.
[CreateAssetMenu(menuName = "Game/Effects/Dog Whistle")]
public class DogWhistleEffect : PowerEffect
{
    public override void ServerApply(PowerContext ctx)
    {
        if (!ctx.net.TryGetComponent(out PlayerDog dog) || !dog.ServerWhistle()) ctx.cancelled = true;
    }
}
