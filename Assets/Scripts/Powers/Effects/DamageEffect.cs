using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Game/Effects/Damage")]
public class DamageEffect : PowerEffect
{
    public float amount = 20f;

    public override void ServerApply(PowerContext ctx)
    {
        var seen = new HashSet<IDamageable>();   // a player has many colliders, so only damage each once
        foreach (var go in ctx.targets)
        {
            var target = go.GetComponentInParent<IDamageable>();
            if (target == null || !seen.Add(target)) continue;

            target.ServerTakeDamage(new DamageInfo
            {
                amount = Mathf.RoundToInt(amount),
                attackerClientId = ctx.ownerClientId,
                hitPoint = ctx.point
            });
        }
    }
}