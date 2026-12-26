using UnityEngine;

// Sticks the flag in the ground in front of the user. How strong it is and how far it reaches is on its prefab, see PlantedFlag.
[CreateAssetMenu(menuName = "Game/Effects/Flag Plant")]
public class FlagPlantEffect : PlaceObjectEffect
{
    [Tooltip("Space around the pole that has to be free of players")]
    public float room = 0.2f;

    [Tooltip("Metres to the side of the hand it was in, so the pole isn't in front of the crosshair")]
    public float aside = 0.7f;

    private static readonly Collider[] overlaps = new Collider[16];

    public override void ServerApply(PowerContext ctx)
    {
        // Always straight ahead, even when looking at the floor or the sky
        Vector3 aim = ctx.aim, origin = ctx.origin;
        ctx.aim = ctx.net.transform.forward;
        Vector3 side = ctx.net.transform.right * (ctx.hand == 0 ? -1f : 1f);
        float way = aside * ctx.UserSize;
        if (!TryHit(ctx.origin, side, way + 0.2f, out _)) ctx.origin += side * way;   // not into a wall
        base.ServerApply(ctx);
        ctx.aim = aim;
        ctx.origin = origin;
        if (ctx.cancelled) return;

        var player = ctx.net.GetComponent<PlayerFlag>();
        var flag = ctx.net.Placed[this].GetComponent<PlantedFlag>();
        flag.ServerSetUp(player, ctx.UserSize);
        player.ServerPlanted(flag);
    }

    protected override bool HasRoom(PowerContext ctx, Vector3 position, Quaternion rotation)
    {
        float size = ctx.UserSize;
        Vector3 up = rotation * Vector3.up;
        int count = Physics.OverlapCapsuleNonAlloc(position + up * (0.3f * size), position + up * (1.8f * size), room * size, overlaps, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (overlaps[i].GetComponentInParent<Movement>() != null) return false;
        return true;
    }
}
