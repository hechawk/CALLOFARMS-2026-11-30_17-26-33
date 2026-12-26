using Unity.Netcode;
using UnityEngine;

// Makes the player look like an object or an enemy. Using it again changes them back, and so does any other power or getting hurt.
// The cooldown starts when they've changed back.
[CreateAssetMenu(menuName = "Game/Effects/Disguise")]
public class DisguiseEffect : PowerEffect
{
    public bool asPlayer;
    [Tooltip("How far away they can copy something. For normal size players.")]
    public float range = 20f;
    [Tooltip("Higher = easier to aim at something")]
    public float aimRadius = 0.35f;

    [Header("As an object")]
    [Tooltip("Too big to copy, in metres")]
    public float maxSize = 9.5f;
    [Tooltip("Walking speed, 1 = normal")]
    [Range(0f, 1f)] public float moveSpeed = 0.6f;

    private static readonly RaycastHit[] hits = new RaycastHit[32];

    public override void ServerApply(PowerContext ctx)
    {
        ctx.cooldownLater = true;
        ctx.animateSlot = -1;
        if (!ctx.net.TryGetComponent(out PlayerDisguise disguise)) { ctx.cancelled = true; return; }
        if (disguise.IsOn && disguise.ServerSlot == ctx.slot) { disguise.ServerReveal(); return; }

        disguise.ServerReveal();   // from the other one, or it would be in the way
        // Aimed at, otherwise the nearest enemy, or one of the player's own props
        NetworkObject target = AimedAt(ctx);
        if (target == null && asPlayer) target = NearestEnemy(ctx);
        if (target == null && asPlayer) { ctx.cancelled = true; return; }

        disguise.ServerStart(this, ctx.slot, target);
    }

    private NetworkObject AimedAt(PowerContext ctx)
    {
        float reach = range * Mathf.Max(1f, ctx.UserSize);
        if (Physics.Raycast(ctx.origin, ctx.aim, out RaycastHit straight, reach, Physics.AllLayers, QueryTriggerInteraction.Ignore) && CanCopy(ctx, straight.collider, out NetworkObject target)) return target;

        // Close enough also counts, as long as nothing is in the way
        NetworkObject nearest = null;
        float distance = float.MaxValue;
        int count = Physics.SphereCastNonAlloc(ctx.origin, aimRadius, ctx.aim, hits, reach, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            if (hits[i].distance >= distance || !CanCopy(ctx, hits[i].collider, out target)) continue;
            Vector3 to = hits[i].collider.bounds.center;
            if (Physics.Linecast(ctx.origin, to, out RaycastHit between, Physics.AllLayers, QueryTriggerInteraction.Ignore) && !between.collider.transform.IsChildOf(target.transform)) continue;
            distance = hits[i].distance;
            nearest = target;
        }
        return nearest;
    }

    private bool CanCopy(PowerContext ctx, Collider collider, out NetworkObject target)
    {
        target = collider.GetComponentInParent<NetworkObject>();
        if (target == null || target == ctx.net.NetworkObject) return false;
        if (target.TryGetComponent(out Movement player)) return asPlayer && CanCopy(player);
        if (asPlayer) return false;
        bool isObject = target.TryGetComponent(out Building _) || target.TryGetComponent(out Turret _) || target.TryGetComponent(out Dino _) || target.TryGetComponent(out Dog _) || target.TryGetComponent(out PlacedShield _)
            || target.TryGetComponent(out ToySoldier _)
            || (target.TryGetComponent(out SizeModifiable _) && !target.TryGetComponent(out Projectile _) && !target.TryGetComponent(out StretchFist _) && !target.TryGetComponent(out GrappleHook _) && !target.TryGetComponent(out Bubble _));
        if (!isObject) return false;

        Vector3 size = PlayerDisguise.SizeOf(target.transform);
        return Mathf.Max(size.x, size.y, size.z) <= maxSize;
    }

    private static bool CanCopy(Movement player) => !player.GetComponent<Health>().IsDead && player.TryGetComponent(out PlayerBody body) && body.Applied;

    private static NetworkObject NearestEnemy(PowerContext ctx)
    {
        Movement nearest = null;
        float closest = float.MaxValue;
        foreach (Movement player in FindObjectsByType<Movement>())
        {
            float distance = Vector3.Distance(player.transform.position, ctx.net.transform.position);
            if (player.gameObject == ctx.net.gameObject || distance >= closest || !CanCopy(player)) continue;
            closest = distance;
            nearest = player;
        }
        return nearest != null ? nearest.GetComponent<NetworkObject>() : null;
    }
}
