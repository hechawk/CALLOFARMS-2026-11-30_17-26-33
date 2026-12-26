using UnityEngine;

// Breaks a building, or a breakable part of the map. Hitting anything else is only a swing, without a cooldown.
[CreateAssetMenu(menuName = "Game/Effects/Demolish")]
public class DemolishEffect : PowerEffect
{
    public float range = 4f;
    [Tooltip("How far off the aim can be")]
    public float radius = 0.3f;

    public override void ServerApply(PowerContext ctx)
    {
        int scenery = ~((1 << ctx.net.gameObject.layer) | (1 << 2));
        bool broke =
            (Physics.Raycast(ctx.origin, ctx.aim, out RaycastHit hit, range, scenery, QueryTriggerInteraction.Ignore) && Break(hit.collider)) ||
            (Physics.SphereCast(ctx.origin, radius, ctx.aim, out hit, range, scenery, QueryTriggerInteraction.Ignore) && Break(hit.collider));

        if (broke) ctx.point = hit.point;
        else ctx.cooldownLater = true;   // and it never starts
    }

    private static bool Break(Collider hit)
    {
        var building = hit.GetComponentInParent<Building>();
        if (building != null)
        {
            building.NetworkObject.Despawn();
            return true;
        }

        var clone = hit.GetComponentInParent<ClonedObject>();
        if (clone != null)
        {
            clone.NetworkObject.Despawn();
            return true;
        }

        DestructibleMap map = DestructibleMap.Instance;
        if (map == null || !map.CanBreak(hit)) return false;
        map.ServerBreak(hit);
        return true;
    }
}
