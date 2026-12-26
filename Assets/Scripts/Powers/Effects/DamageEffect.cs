using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Game/Effects/Damage")]
public class DamageEffect : PowerEffect
{
    public float amount = 20f;

    public override void ServerApply(PowerContext ctx)
    {
        var seen = new HashSet<IDamageable>();   // a player has many colliders, so only damage each once
        bool hitSomeone = false;
        foreach (var go in ctx.targets)
        {
            var target = go.GetComponentInParent<IDamageable>();
            if (target == null || !seen.Add(target)) continue;

            bool dealt = target.ServerTakeDamage(new DamageInfo
            {
                amount = amount > 0f ? Mathf.Max(1, Mathf.RoundToInt(amount * ctx.size * ctx.damage * ctx.FarBonus(ctx.point))) : 0,
                attackerClientId = ctx.ownerClientId,
                hitPoint = ctx.point,
                from = ctx.from,
                shot = ctx.shot
            });

            // Hurting yourself shouldn't show a hit marker
            bool isSelf = ctx.net != null && target is Component c && c.gameObject == ctx.net.gameObject;
            if (dealt && !isSelf) hitSomeone = true;
        }

        // net is null if the attacker left while their projectile was in flight
        if (hitSomeone && ctx.net != null) ctx.net.BroadcastEvent(PlayerEvent.Hit, ctx.point);
    }
}