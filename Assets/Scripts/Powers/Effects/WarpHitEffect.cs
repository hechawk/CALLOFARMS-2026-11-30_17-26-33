using UnityEngine;

// Sends the enemy who was hit to a random place on the map. A bubble or a raised shield takes it instead.
[CreateAssetMenu(menuName = "Game/Effects/Warp Hit")]
public class WarpHitEffect : PowerEffect
{
    public override void ServerApply(PowerContext ctx)
    {
        if (ctx.net == null || ctx.targets.Count == 0 || ctx.targets[0] == null) return;
        if (ctx.targets[0].TryGetComponent(out Bubble bubble)) { bubble.ServerPop(); return; }   // saves whoever is inside

        var other = ctx.targets[0].GetComponentInParent<PlayerWarp>();
        if (other == null || other.gameObject == ctx.net.gameObject || PlayerTeam.Allied(ctx.net, other)) return;
        if (DuelArena.Instance != null && DuelArena.Instance.Contains(other.transform.position)) return;   // no way out of a duel

        var health = other.GetComponent<Health>();
        if (health.ServerBubble != null) { health.ServerBubble.ServerPop(); return; }
        if (!other.ServerCanWarp || health.ServerProtected || other.GetComponent<PlayerShield>().ServerAbsorb(ctx.from, 0f)) return;
        if (other.ServerWarp(RandomSpot.Find(other.GetComponent<PlayerNetwork>(), other.transform.position))) ctx.net.BroadcastEvent(PlayerEvent.Hit, ctx.point);   // hit marker
    }
}
