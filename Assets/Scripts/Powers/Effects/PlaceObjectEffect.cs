using Unity.Netcode;
using UnityEngine;

// Puts an object on the ground where the player looks. Placing another one removes the first.
// With no ground in reach, the power does nothing and costs nothing.
[CreateAssetMenu(menuName = "Game/Effects/Place Object")]
public class PlaceObjectEffect : PowerEffect
{
    [Tooltip("Stands on its pivot. Needs a NetworkObject.")]
    public NetworkObject prefab;
    [Tooltip("How far away it can be placed")]
    public float reach = 3f;
    [Tooltip("How far below that point the ground can be")]
    public float maxDrop = 5f;
    [Range(0f, 90f)] public float maxSlope = 40f;

    private static readonly RaycastHit[] hits = new RaycastHit[16];

    public override void ServerApply(PowerContext ctx)
    {
        if (!TryFindGround(ctx, out RaycastHit ground)) { ctx.cancelled = true; return; }

        Vector3 forward = Vector3.ProjectOnPlane(ctx.net.transform.forward, ground.normal);
        Quaternion rotation = Quaternion.LookRotation(forward, ground.normal);
        if (!HasRoom(ctx, ground.point, rotation)) { ctx.cancelled = true; return; }

        if (ctx.net.Placed.TryGetValue(this, out NetworkObject old) && old != null && old.IsSpawned) old.Despawn();

        NetworkObject placed = Instantiate(prefab, ground.point, rotation);
        placed.SpawnWithOwnership(ctx.ownerClientId);   // so it goes away if the player leaves
        ctx.net.Placed[this] = placed;

        ctx.point = ground.point;
        ctx.normal = ground.normal;
    }

    // For solid objects that mustn't end up inside a player
    protected virtual bool HasRoom(PowerContext ctx, Vector3 position, Quaternion rotation) => true;

    private bool TryFindGround(PowerContext ctx, out RaycastHit ground)
    {
        // Big players reach further, past their own body and from higher up
        float size = Mathf.Max(1f, ctx.UserSize), reach = this.reach * size, maxDrop = this.maxDrop * size;

        // Looking straight at the ground
        bool hitSomething = TryHit(ctx.origin, ctx.aim, reach, out ground);
        if (hitSomething && IsGround(ground)) return true;

        // Otherwise the ground below where they look, just in front of anything in the way
        Vector3 from = hitSomething ? ground.point + ground.normal * 0.3f : ctx.origin + ctx.aim * reach;
        return TryHit(from, Vector3.down, maxDrop, out ground) && IsGround(ground);
    }

    private bool IsGround(RaycastHit hit) => Vector3.Angle(hit.normal, Vector3.up) <= maxSlope;

    // Nearest piece of scenery. Players, projectiles and other placed things don't count.
    public static bool TryHit(Vector3 from, Vector3 direction, float distance, out RaycastHit nearest)
    {
        nearest = default;
        bool found = false;
        int count = Physics.RaycastNonAlloc(from, direction, hits, distance, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            if (found && hits[i].distance >= nearest.distance) continue;
            if (!Building.IsScenery(hits[i].collider)) continue;
            nearest = hits[i];
            found = true;
        }
        return found;
    }
}
