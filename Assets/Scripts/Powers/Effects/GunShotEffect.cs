using System.Collections.Generic;
using UnityEngine;

// One shot of a gun: one or more bullets that spread out, and hurt less far away. Everyone hit takes the damage of all their bullets at once.
[CreateAssetMenu(menuName = "Game/Effects/Gun Shot")]
public class GunShotEffect : PowerEffect
{
    [Tooltip("Per bullet")]
    public float damage = 15f;
    public int bullets = 1;
    [Tooltip("Damage is multiplied by this for the head. 1 = no headshots")]
    public float headshot = 1f;

    [Header("How far off the crosshair, in degrees")]
    public float hipSpread = 2f;
    public float aimSpread = 0.3f;

    [Header("Distance, in metres")]
    public float range = 100f;
    [Tooltip("Full damage up to here")]
    public float fullDamageTo = 30f;
    [Tooltip("From here on only the part below is left")]
    public float leastDamageFrom = 70f;
    [Range(0f, 1f)] public float leastDamage = 0.6f;

    public LayerMask hitMask = ~0;

    private const float HeadPart = 0.36f;   // of the collider, which is a bit taller than most heads

    public override void ServerApply(PowerContext ctx)
    {
        bool aiming = ctx.net.TryGetComponent(out PowerController powers) && powers.AimingHand == ctx.hand;
        float spread = Mathf.Tan((aiming ? aimSpread * ctx.spread : hipSpread) * Mathf.Deg2Rad);
        Quaternion forward = Quaternion.LookRotation(ctx.aim);
        var hurt = new Dictionary<IDamageable, (float amount, Vector3 point)>();

        ctx.targets.Clear();
        ctx.bulletEnds.Clear();
        ctx.point = ctx.origin + ctx.aim * range;
        for (int i = 0; i < bullets; i++)
        {
            Vector2 off = Random.insideUnitCircle * spread;
            Vector3 way = forward * new Vector3(off.x, off.y, 1f).normalized;
            if (!RaycastEffect.Cast(ctx.net, ctx.origin, way, range, 0f, hitMask, out RaycastHit hit))
            {
                ctx.bulletEnds.Add(ctx.origin + way * range);
                continue;
            }
            ctx.bulletEnds.Add(hit.point);

            ctx.point = hit.point;
            ctx.targets.Add(hit.collider.gameObject);
            var target = hit.collider.GetComponentInParent<IDamageable>();
            if (target == null) continue;

            float far = Mathf.InverseLerp(fullDamageTo, leastDamageFrom, Vector3.Distance(ctx.origin, hit.point));
            float amount = damage * ctx.size * ctx.FarBonus(hit.point) * Mathf.Lerp(1f, leastDamage, far) * (headshot != 1f && IsHead(hit) ? headshot : 1f);
            hurt[target] = (hurt.TryGetValue(target, out var before) ? before.amount + amount : amount, hit.point);
        }

        bool hitSomeone = false;
        foreach (var (target, (amount, point)) in hurt)
            hitSomeone |= target.ServerTakeDamage(new DamageInfo
            {
                amount = Mathf.Max(1, Mathf.RoundToInt(amount)),
                attackerClientId = ctx.ownerClientId,
                hitPoint = point,
                from = ctx.from,
                shot = true
            });
        if (hitSomeone) ctx.net.BroadcastEvent(PlayerEvent.Hit, ctx.point);
    }

    // Only the body itself: a disguise or a building doesn't have a head
    private static bool IsHead(in RaycastHit hit) =>
        hit.collider is CharacterController body && hit.point.y > body.bounds.max.y - body.bounds.size.y * HeadPart;
}
