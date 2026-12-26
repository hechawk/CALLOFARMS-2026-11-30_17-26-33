using UnityEngine;

// Takes health from the player's own zombies and heals them with it. Does nothing if they aren't hurt or have no zombies near.
[CreateAssetMenu(menuName = "Game/Effects/Zombie Drain")]
public class ZombieDrainEffect : PowerEffect
{
    [Tooltip("The most in one use, from all zombies together, for a player of normal size")]
    public float amount = 40f;
    public float range = 25f;

    public override void ServerApply(PowerContext ctx)
    {
        if (!ctx.net.TryGetComponent(out PlayerZombies zombies) || !zombies.ServerDrain(amount, range)) ctx.cancelled = true;
    }
}
