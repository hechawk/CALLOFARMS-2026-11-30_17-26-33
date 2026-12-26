using UnityEngine;

// Puts the enemy in front of the user on their side for a while, see PlayerTeam. The power's cooldown starts when that's over.
[CreateAssetMenu(menuName = "Game/Effects/Make Ally")]
public class MakeAllyEffect : PowerEffect
{
    [Tooltip("For a player of normal size, a bigger one reaches further")]
    public float range = 3f;
    [Tooltip("How far off the crosshair they can be, in degrees")]
    public float angle = 30f;
    public float seconds = 10f;
    [Tooltip("Cooldown when it hits nobody")]
    public float missCooldown = 1f;

    public override void ServerApply(PowerContext ctx)
    {
        var user = ctx.net.GetComponent<PlayerTeam>();
        bool duelling = DuelArena.Instance != null && DuelArena.Instance.Contains(ctx.net.transform.position);
        if (user.ServerHasAlly || duelling) { ctx.cancelled = true; return; }

        ctx.cooldownLater = true;
        Movement best = null;
        float bestAngle = float.MaxValue;
        foreach (Movement enemy in PlayerMagnet.FindEnemies(ctx, range * ctx.UserSize, angle))
        {
            float off = Vector3.Angle(enemy.transform.position - ctx.origin, ctx.aim);
            if (off >= bestAngle || enemy.GetComponent<Health>().ServerProtected) continue;
            best = enemy;
            bestAngle = off;
        }

        bool blocked = best != null && best.TryGetComponent(out PlayerShield shield) && shield.ServerAbsorb(ctx.from, 0f);
        if (best == null || blocked)
        {
            ctx.net.GetComponent<PowerController>().ServerStartCooldown(ctx.slot, missCooldown);
            return;
        }

        if (best.TryGetComponent(out PlayerDisguise disguise)) disguise.ServerReveal();
        user.ServerMakeAlly(best.GetComponent<PlayerTeam>(), seconds, ctx.slot);
        ctx.net.BroadcastEvent(PlayerEvent.Hit, best.transform.position);   // hit marker
    }
}
