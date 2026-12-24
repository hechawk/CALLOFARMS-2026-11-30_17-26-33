using Unity.Netcode;
using UnityEngine;

// Marks the ground where the player points, then missiles rain down on it. Put a Ray Target before it.
// Pointing at the sky does nothing and costs nothing.
[CreateAssetMenu(menuName = "Game/Effects/Airstrike")]
public class AirstrikeEffect : PowerEffect
{
    [Tooltip("A network prefab with an Airstrike: the marker on the ground")]
    public NetworkObject marker;
    public ProjectileData missile;

    [Header("Strike")]
    [Tooltip("Seconds of warning before the first one lands")]
    public float warning = 1.5f;
    public int missiles = 5;
    [Tooltip("Seconds between them")]
    public float interval = 0.25f;
    [Tooltip("The first lands in the middle, the others anywhere in this radius")]
    public float radius = 5f;
    [Tooltip("How high above the target they appear")]
    public float height = 35f;

    private static readonly RaycastHit[] hits = new RaycastHit[16];

    public override void ServerApply(PowerContext ctx)
    {
        if (ctx.targets.Count == 0 || !TryFindGround(ctx.point + ctx.normal * 0.3f, out RaycastHit ground)) { ctx.cancelled = true; return; }

        NetworkObject placed = Instantiate(marker, ground.point, Quaternion.FromToRotation(Vector3.up, ground.normal));
        placed.SpawnWithOwnership(ctx.ownerClientId);
        placed.GetComponent<Airstrike>().ServerStart(this, ctx);
    }

    // Under what they pointed at, which can be a wall or a player
    private static bool TryFindGround(Vector3 from, out RaycastHit nearest)
    {
        nearest = default;
        bool found = false;
        int count = Physics.RaycastNonAlloc(from, Vector3.down, hits, 60f, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            if (found && hits[i].distance >= nearest.distance) continue;
            if (hits[i].collider.GetComponentInParent<NetworkObject>() != null) continue;
            nearest = hits[i];
            found = true;
        }
        return found;
    }
}
