using UnityEngine;

// For the projectile of a Challenge: takes the thrower and the player it hit to the duel arena
[CreateAssetMenu(menuName = "Game/Effects/Challenge Hit")]
public class ChallengeHitEffect : PowerEffect
{
    public override void ServerApply(PowerContext ctx)
    {
        if (ctx.net != null) ctx.net.GetComponent<PlayerDuel>().ServerHit(ctx);
    }
}
