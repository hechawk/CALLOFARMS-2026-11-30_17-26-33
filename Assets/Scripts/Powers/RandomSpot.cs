using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

// Picks somewhere on the map to send a player. Server only. It uses the WalkMap, so call WalkMap.Prepare well before it's needed.
public static class RandomSpot
{
    private const int Tries = 40;
    private const float FromHere = 15f, FromEnemies = 8f;   // metres, if there is such a place

    private static NavMeshPath path;

    // On the ground, and somewhere you can walk to from a spawn point, so never on a closed off roof or in the duel arena.
    // forWhom: the ones on their side don't count as enemies. here: where they come from.
    public static Vector3 Find(PlayerNetwork forWhom, Vector3 here)
    {
        var enemies = new List<Vector3>();
        foreach (Movement other in Object.FindObjectsByType<Movement>())
            if (other.gameObject != forWhom.gameObject && !PlayerTeam.Allied(other, forWhom) && !other.GetComponent<Health>().IsDead) enemies.Add(other.transform.position);

        Vector3 best = default;
        float bestScore = float.MinValue;
        if (TryFindStart(out Vector3 start))
        {
            NavMeshTriangulation map = NavMesh.CalculateTriangulation();
            float[] sums = AreaSums(map);
            path ??= new NavMeshPath();
            for (int i = 0; i < Tries && bestScore < 0f; i++)
            {
                Vector3 point = PointOn(map, sums);
                if (!NavMesh.CalculatePath(point, start, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                if (!PlaceObjectEffect.TryHit(point + Vector3.up * 0.5f, Vector3.down, 1.5f, out RaycastHit ground) || !HasRoom(ground.point, forWhom.transform.lossyScale.y)) continue;

                // 0 = far enough from everything. Otherwise the best of what there is.
                float score = Mathf.Min(0f, Vector3.Distance(point, here) - FromHere);
                foreach (Vector3 enemy in enemies) score = Mathf.Min(score, Vector3.Distance(point, enemy) - FromEnemies);
                if (score <= bestScore) continue;
                bestScore = score;
                best = ground.point;
            }
        }
        if (bestScore > float.MinValue) return best;

        // No map of where to walk yet
        Vector3 spawn = MatchManager.Instance != null ? MatchManager.Instance.ServerPickSpawn(forWhom.OwnerClientId) : here;
        return PlaceObjectEffect.TryHit(spawn, Vector3.down, 5f, out RaycastHit below) ? below.point : spawn;
    }

    // High and wide enough to stand there, also at their size
    private static bool HasRoom(Vector3 ground, float scale)
    {
        const float Radius = 0.45f, Height = 2.1f, Gap = 0.25f;   // the gap is for slopes
        return !Physics.CheckCapsule(ground + Vector3.up * ((Radius + Gap) * scale), ground + Vector3.up * ((Height + Gap - Radius) * scale), Radius * scale,
                                     Physics.AllLayers, QueryTriggerInteraction.Ignore);
    }

    private static bool TryFindStart(out Vector3 start)
    {
        foreach (SpawnPoint spawn in Object.FindObjectsByType<SpawnPoint>())
            if (NavMesh.SamplePosition(spawn.transform.position, out NavMeshHit hit, 3f, NavMesh.AllAreas)) { start = hit.position; return true; }
        start = default;
        return false;
    }

    // So big triangles are picked more often than small ones
    private static float[] AreaSums(NavMeshTriangulation map)
    {
        var sums = new float[map.indices.Length / 3];
        float sum = 0f;
        for (int i = 0; i < sums.Length; i++)
        {
            Vector3 a = map.vertices[map.indices[i * 3]], b = map.vertices[map.indices[i * 3 + 1]], c = map.vertices[map.indices[i * 3 + 2]];
            sum += Vector3.Cross(b - a, c - a).magnitude;
            sums[i] = sum;
        }
        return sums;
    }

    private static Vector3 PointOn(NavMeshTriangulation map, float[] sums)
    {
        int i = System.Array.BinarySearch(sums, Random.value * sums[^1]);
        if (i < 0) i = Mathf.Min(~i, sums.Length - 1);
        Vector3 a = map.vertices[map.indices[i * 3]], b = map.vertices[map.indices[i * 3 + 1]], c = map.vertices[map.indices[i * 3 + 2]];
        float u = Random.value, v = Random.value;
        if (u + v > 1f) { u = 1f - u; v = 1f - v; }
        return a + (b - a) * u + (c - a) * v;
    }
}
