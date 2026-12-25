using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// Puts up a random building where the player points, out of those that fit there. If none do, nothing happens and it costs nothing.
[CreateAssetMenu(menuName = "Game/Effects/Build")]
public class BuildEffect : PowerEffect
{
    public Building[] buildings;
    [Tooltip("One more removes the player's oldest")]
    public int maxPerPlayer = 3;
    public float reach = 14f;
    [Tooltip("How far below that point the ground can be")]
    public float maxDrop = 10f;
    [Tooltip("Keep this much space around spawn points")]
    public float spawnPointSpace = 2f;

    private const float MaxSlope = 15f, MaxUneven = 0.35f, HeadRoom = 2.1f;

    public override void ServerApply(PowerContext ctx)
    {
        int scenery = ~((1 << ctx.net.gameObject.layer) | (1 << 2));
        if (!TryFindGround(ctx, scenery, out Vector3 ground)) { ctx.cancelled = true; return; }

        Quaternion rotation = Quaternion.Euler(0f, ctx.net.transform.eulerAngles.y, 0f);
        List<Building> shuffled = new(buildings);
        for (int i = shuffled.Count - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            (shuffled[i], shuffled[j]) = (shuffled[j], shuffled[i]);
        }

        // Pointing just in front of a wall leaves no room, so try a bit closer too
        for (int back = 0; back <= 3; back++)
            foreach (Building building in shuffled)
            {
                Vector3 position = ground + rotation * Vector3.back * back;
                if (!Fits(building.Space, ref position, rotation, scenery)) continue;
                Build(ctx, building, position, rotation);
                return;
            }
        ctx.cancelled = true;
    }

    private void Build(PowerContext ctx, Building prefab, Vector3 position, Quaternion rotation)
    {
        List<Building> mine = Building.All.FindAll(b => b.OwnerClientId == ctx.ownerClientId);
        for (int i = 0; i <= mine.Count - maxPerPlayer; i++) mine[i].NetworkObject.Despawn();

        Building placed = Instantiate(prefab, position, rotation);
        placed.NetworkObject.SpawnWithOwnership(ctx.ownerClientId);   // so it goes away if the player leaves
        placed.ServerPushPlayersOut();
        ctx.point = position;
        ctx.normal = Vector3.up;
    }

    private bool TryFindGround(PowerContext ctx, int scenery, out Vector3 ground)
    {
        bool hitSomething = Physics.Raycast(ctx.origin, ctx.aim, out RaycastHit hit, reach, scenery, QueryTriggerInteraction.Ignore);
        if (!hitSomething || !IsFlat(hit))
        {
            // The ground below where they look, just in front of anything in the way
            Vector3 from = hitSomething ? hit.point + hit.normal * 0.3f : ctx.origin + ctx.aim * reach;
            if (!Physics.Raycast(from, Vector3.down, out hit, maxDrop, scenery, QueryTriggerInteraction.Ignore) || !IsFlat(hit)) { ground = default; return false; }
        }
        ground = hit.point;
        return true;
    }

    private static bool IsFlat(RaycastHit hit) => Vector3.Angle(hit.normal, Vector3.up) <= MaxSlope;

    private bool Fits(Bounds space, ref Vector3 position, Quaternion rotation, int scenery)
    {
        // Ground under the middle and every corner
        for (int x = -1; x <= 1; x++)
            for (int z = -1; z <= 1; z++)
            {
                Vector3 spot = position + rotation * new Vector3(space.center.x + x * (space.extents.x - 0.1f), MaxUneven, space.center.z + z * (space.extents.z - 0.1f));
                if (!Physics.Raycast(spot, Vector3.down, MaxUneven * 2f, scenery, QueryTriggerInteraction.Ignore)) return false;
            }

        // Nothing in the way, with room to stand on top
        Vector3 half = new(space.extents.x, (space.size.y + HeadRoom - MaxUneven) * 0.5f, space.extents.z);
        Vector3 centre = position + rotation * new Vector3(space.center.x, MaxUneven + half.y, space.center.z);
        if (Physics.CheckBox(centre, half - Vector3.one * 0.02f, rotation, scenery, QueryTriggerInteraction.Ignore)) return false;

        // Not on a spawn point, or on something a player put down
        foreach (SpawnPoint spawn in FindObjectsByType<SpawnPoint>())
            if (IsNear(spawn.transform.position, centre, half, rotation, spawnPointSpace)) return false;
        foreach (PlayerNetwork player in FindObjectsByType<PlayerNetwork>())
            foreach (NetworkObject thing in player.Placed.Values)
                if (thing != null && IsNear(thing.transform.position, centre, half, rotation, 0.6f)) return false;
        return true;
    }

    private static bool IsNear(Vector3 point, Vector3 centre, Vector3 half, Quaternion rotation, float margin)
    {
        Vector3 local = Quaternion.Inverse(rotation) * (point - centre);
        return Mathf.Abs(local.x) < half.x + margin && Mathf.Abs(local.z) < half.z + margin && Mathf.Abs(local.y) < half.y + 1f;
    }
}
