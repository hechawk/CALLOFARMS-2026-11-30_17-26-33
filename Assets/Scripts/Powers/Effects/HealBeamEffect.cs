using UnityEngine;

// A beam that heals allies and hurts enemies. For a Hold power, which uses it again and again; it does its own aiming.
[CreateAssetMenu(menuName = "Game/Effects/Heal Beam")]
public class HealBeamEffect : PowerEffect
{
    [Header("For a player of normal size, a bigger one has more of everything")]
    public float range = 20f;
    [Tooltip("Health an ally gets every use. With a cooldown of 0.1 that's 10 times a second.")]
    public float healing = 2.5f;
    [Tooltip("Damage to an enemy every use")]
    public float damage = 2f;

    [Header("Aiming")]
    [Tooltip("Thickness, so it's easier to keep on someone")]
    public float radius = 0.2f;

    [Header("Heat")]
    [Tooltip("Uses in a row before it overheats")]
    [Min(1)] public int usesToOverheat = 40;
    [Tooltip("Seconds it can't be used after overheating. Letting go in time cools it just as fast.")]
    public float coolTime = 3f;

    public override void ServerApply(PowerContext ctx)
    {
        float size = ctx.UserSize;
        Component ally = Aim(ctx, range * size, out bool found, out RaycastHit hit);
        ctx.point = found ? hit.point : ctx.origin + ctx.aim * (range * size);
        ctx.animateSlot = -1;   // it's steady, not a shot every time
        ctx.friendlyBeam = ally != null;

        if (ally != null) ally.GetComponent<PlayerHealer>().ServerHealed(healing * size);
        else if (found && hit.collider.GetComponentInParent<IDamageable>() is IDamageable victim)
        {
            // Whole numbers only, so a small player hurts less often instead of less
            float exact = damage * size;
            int amount = Mathf.FloorToInt(exact) + (Random.value < exact % 1f ? 1 : 0);
            bool hurt = amount > 0 && victim.ServerTakeDamage(new DamageInfo
            {
                amount = amount,
                attackerClientId = ctx.ownerClientId,
                hitPoint = hit.point,
                from = ctx.from,
                shot = true
            });
            if (hurt) ctx.net.BroadcastEvent(PlayerEvent.Hit, hit.point);
        }

        if (!ctx.net.GetComponent<PlayerHealer>().ServerHeatUp(usesToOverheat, coolTime)) return;
        ctx.cooldownLater = true;
        ctx.net.GetComponent<PowerController>().ServerStartCooldown(ctx.slot, coolTime);
    }

    // Returns the ally it reaches, or null. Allies behind a dome or planted shield of your own side are reached too, enemies aren't.
    private Component Aim(PowerContext ctx, float reach, out bool found, out RaycastHit first)
    {
        found = RaycastEffect.Cast(ctx.net, ctx.origin, ctx.aim, reach, radius, Physics.AllLayers, out first);
        RaycastHit hit = first;
        float gone = 0f;
        for (int i = 0; i < 4 && hit.collider != null; i++)
        {
            var player = hit.collider.GetComponentInParent<Health>();
            if (player != null && PlayerTeam.Allied(player, ctx.net)) { first = hit; return player; }
            if (!IsOwnCover(hit.collider, ctx.net)) return null;

            gone += hit.distance + 0.02f;   // a cast doesn't see what it starts inside
            if (gone >= reach || !RaycastEffect.Cast(ctx.net, ctx.origin + ctx.aim * gone, ctx.aim, reach - gone, radius, Physics.AllLayers, out hit)) return null;
        }
        return null;
    }

    private static bool IsOwnCover(Collider thing, PlayerNetwork user)
    {
        if (thing.GetComponentInParent<BubbleDome>() is BubbleDome dome) return dome.OwnerClientId == user.OwnerClientId || PlayerTeam.Allied(dome.OwnerClientId, user);
        return thing.GetComponentInParent<PlacedShield>() is PlacedShield shield && shield.Owner != null &&
               (shield.Owner.gameObject == user.gameObject || PlayerTeam.Allied(shield.Owner, user));
    }
}
