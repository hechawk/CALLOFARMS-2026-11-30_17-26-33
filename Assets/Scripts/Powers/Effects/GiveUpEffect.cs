using UnityEngine;

// Leaves a duel early, for some health. It never kills. Outside a duel it does nothing and costs nothing.
[CreateAssetMenu(menuName = "Game/Effects/Give Up")]
public class GiveUpEffect : PowerEffect
{
    [Tooltip("At normal size")]
    public int healthCost = 30;

    public override void ServerApply(PowerContext ctx)
    {
        if (DuelArena.Instance == null || !DuelArena.Instance.ServerGiveUp(ctx.net.GetComponent<PlayerDuel>())) { ctx.cancelled = true; return; }

        var health = ctx.net.GetComponent<Health>();
        health.ServerTakeDamage(new DamageInfo
        {
            amount = Mathf.Min(Mathf.RoundToInt(healthCost * ctx.UserSize), health.Current.Value - 1),
            attackerClientId = ulong.MaxValue,
            hitPoint = ctx.origin,
            from = ctx.origin
        });
    }
}
