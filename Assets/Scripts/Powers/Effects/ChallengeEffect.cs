using UnityEngine;

// Shoots a challenge. Whoever it hits has to fight a duel, see DuelArena. The power's own cooldown starts after the duel.
// The projectile needs a Challenge Hit on impact.
[CreateAssetMenu(menuName = "Game/Effects/Challenge")]
public class ChallengeEffect : PowerEffect
{
    public ProjectileData projectile;
    [Tooltip("Cooldown when it hits nobody")]
    public float missCooldown = 4f;

    public override void ServerApply(PowerContext ctx)
    {
        if (ctx.net.GetComponent<PlayerDuel>().ServerShoot(this, ctx)) ctx.cooldownLater = true;
        else ctx.cancelled = true;
    }
}
