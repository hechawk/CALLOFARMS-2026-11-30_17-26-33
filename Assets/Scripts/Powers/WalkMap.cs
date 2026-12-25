using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

// Where creatures can walk. Server only: the first creature creates it, and it goes away with the scene.
// It checks the world by itself, so new, broken and resized buildings and walls all count.
public class WalkMap : MonoBehaviour
{
    private const float CheckInterval = 0.4f;

    private static WalkMap instance;

    private readonly List<NavMeshBuildSource> sources = new();
    private readonly List<NavMeshBuildMarkup> noMarkups = new();
    private NavMeshData data;
    private NavMeshDataInstance added;
    private AsyncOperation building;
    private float nextCheck;
    private int builtFrom;

    public static void Prepare()
    {
        if (instance == null) instance = new GameObject("Walk Map").AddComponent<WalkMap>();
    }

    private void Awake()
    {
        data = new NavMeshData();
        added = NavMesh.AddNavMeshData(data);
    }

    private void OnDestroy()
    {
        added.Remove();
        if (data != null) Destroy(data);
    }

    private void Update()
    {
        if (Time.time < nextCheck || (building != null && !building.isDone)) return;
        nextCheck = Time.time + CheckInterval;

        Bounds bounds = Collect(out int state);
        if (state == builtFrom) return;
        builtFrom = state;

        NavMeshBuildSettings settings = NavMesh.GetSettingsByID(0);
        settings.agentRadius = 0.4f;
        settings.agentHeight = 1.6f;
        settings.agentClimb = 0.45f;
        settings.agentSlope = 48f;
        building = NavMeshBuilder.UpdateNavMeshDataAsync(data, settings, sources, bounds);   // spread over a few frames
    }

    // state changes when anything was added, removed, moved or resized
    private Bounds Collect(out int state)
    {
        int layers = ~(LayerMask.GetMask("Player") | (1 << 2));
        NavMeshBuilder.CollectSources(new Bounds(Vector3.zero, Vector3.one * 1000f), layers, NavMeshCollectGeometry.PhysicsColliders, 0, noMarkups, sources);
        sources.RemoveAll(s => s.component is not Collider c || !c.enabled || !IsSolid(c));

        state = sources.Count;
        Bounds bounds = default;
        for (int i = 0; i < sources.Count; i++)
        {
            var solid = (Collider)sources[i].component;
            state = System.HashCode.Combine(state, solid.GetEntityId(), solid.transform.localToWorldMatrix);
            if (i == 0) bounds = solid.bounds;
            else bounds.Encapsulate(solid.bounds);
        }
        bounds.Expand(2f);
        return bounds;
    }

    // The map, buildings and crates, but not what players put down
    private static bool IsSolid(Collider c)
    {
        var thing = c.GetComponentInParent<NetworkObject>();
        return thing == null || thing.TryGetComponent(out Building _) || thing.TryGetComponent(out SizeModifiable _);
    }
}
