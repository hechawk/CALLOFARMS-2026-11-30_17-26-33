using Unity.Netcode;
using UnityEngine;

// Points the effects after it at something this player placed, e.g. put it before a Teleport.
// If it isn't there, the power does nothing and costs nothing.
[CreateAssetMenu(menuName = "Game/Effects/Target Placed Object")]
public class TargetPlacedObjectEffect : PowerEffect
{
    [Tooltip("The effect that placed it")]
    public PlaceObjectEffect placedBy;

    public override void ServerApply(PowerContext ctx)
    {
        if (ctx.net == null || !ctx.net.Placed.TryGetValue(placedBy, out NetworkObject placed) || placed == null)
        {
            ctx.cancelled = true;
            return;
        }

        ctx.point = placed.transform.position;
        ctx.normal = placed.transform.up;
        ctx.targets.Clear();
        ctx.targets.Add(placed.gameObject);
    }
}
