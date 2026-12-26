using Unity.Netcode;
using UnityEngine;

// Makes one more of something, on the side of a player, standing on a point with that side forwards. Spawns it too. Null = that isn't possible anymore.
public delegate NetworkObject CopyRecipe(PlayerNetwork by, Vector3 ground, Quaternion facing);

// Something a Cloning Device can copy in its own way. Crates, parts of the map and players don't need this, see Copies.
public interface ICopyable
{
    string CopyName { get; }

    // Server only. How it is right now, so it can still be made when this one is gone.
    CopyRecipe ServerCopy();
}

// Finding what can be copied, and how. Also used by the HUD.
public static class Copies
{
    private static readonly RaycastHit[] hits = new RaycastHit[32];

    // What someone aims at, or null. Close enough also counts, as long as nothing is in the way.
    public static Component Find(PlayerNetwork by, CloneTargetEffect settings, Vector3 eye, Vector3 aim, out string name)
    {
        float reach = settings.range * Mathf.Max(1f, by.transform.lossyScale.y);
        if (RaycastEffect.Cast(by, eye, aim, reach, 0f, Physics.AllLayers, out RaycastHit straight) && Identify(straight.collider, settings, out name) is Component aimed) return aimed;

        Component best = null;
        string bestName = null;
        float nearest = float.MaxValue;
        int count = Physics.SphereCastNonAlloc(eye, settings.aimRadius, aim, hits, reach, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Collider near = hits[i].collider;
            if (hits[i].distance >= nearest || near.transform.IsChildOf(by.transform) || near.GetComponentInParent<NetworkObject>() is not NetworkObject its || its == null) continue;   // the map has to be aimed at
            Component found = Identify(near, settings, out string nearName);
            Vector3 way = near.bounds.center - eye;
            if (found == null || PlaceObjectEffect.TryHit(eye, way.normalized, way.magnitude, out RaycastHit between) && !between.transform.IsChildOf(found.transform)) continue;
            nearest = hits[i].distance;
            best = found;
            bestName = nearName;
        }
        name = bestName;
        return best;
    }

    private static Component Identify(Collider hit, CloneTargetEffect settings, out string name)
    {
        name = null;
        var player = hit.GetComponentInParent<PlayerDisguise>();
        if (player != null)
        {
            // Not someone hidden, that would give them away. Someone looking like a player is copied as that player.
            if (player.IsObject || PlayerSmoke.Hides(player) || player.GetComponent<Health>().IsDead || player.GetComponent<Movement>().Transformed) return null;
            if (player.IsPlayer) player = PlayerTeam.Of(player.CopiedPlayer) is PlayerTeam other && other != null ? other.GetComponent<PlayerDisguise>() : player;
            name = GameHUD.NameOf(player.OwnerClientId);
            return player;
        }

        var thing = hit.GetComponentInParent<NetworkObject>();
        if (thing != null && thing.TryGetComponent(out ICopyable copyable))
        {
            name = copyable.CopyName;
            return name != null ? (Component)copyable : null;
        }

        // Crates, barrels and bushes, and parts of the map that aren't too big
        if (thing != null && PropPrefab(thing) != null) { name = NiceName(thing.name.Replace("Prop", "")); return thing; }
        if (DestructibleMap.Instance == null || DestructibleMap.Instance.IndexOf(hit) < 0) return null;
        Vector3 size = hit.bounds.size;
        if (Mathf.Max(size.x, size.y, size.z) > settings.maxSize) return null;
        name = NiceName(hit.name);
        return hit;
    }

    // Server only
    public static CopyRecipe RecipeFor(Component what, PlayerNetwork by, CloneTargetEffect settings)
    {
        float turned = what.transform.eulerAngles.y - by.transform.eulerAngles.y;   // objects are placed the way they were seen
        switch (what)
        {
            case ICopyable copyable: return copyable.ServerCopy();
            case PlayerDisguise player: return PlayerClone.Recipe(player.NetworkObject, settings.decoy, settings.decoyHealth, player.GetComponent<SizeModifiable>().Current.Value, null);
            case NetworkObject prop:
                NetworkObject prefab = PropPrefab(prop);
                float size = prop.GetComponent<SizeModifiable>().Current.Value;
                return (owner, ground, facing) => Solid(Spawn(prefab, owner, ground, facing * Quaternion.Euler(0f, turned, 0f), o => o.GetComponent<SizeModifiable>().ServerStartAt(size)));
            case Collider piece:
                int index = DestructibleMap.Instance.IndexOf(piece);
                float pieceSize = piece.TryGetComponent(out SizeModifiable resized) ? resized.Current.Value : 1f;
                return ClonedObject.Recipe(settings.mapPiece, index, pieceSize, turned);
        }
        return null;
    }

    public static NetworkObject Spawn(NetworkObject prefab, PlayerNetwork owner, Vector3 at, Quaternion rotation, System.Action<NetworkObject> setUp)
    {
        NetworkObject copy = Object.Instantiate(prefab, at, rotation);
        setUp?.Invoke(copy);
        copy.SpawnWithOwnership(owner.OwnerClientId);   // so it goes away if the player leaves
        return copy;
    }

    // Nobody may end up inside it
    public static NetworkObject Solid(NetworkObject copy)
    {
        Physics.SyncTransforms();
        Collider[] solids = copy.GetComponentsInChildren<Collider>();
        foreach (Movement player in Object.FindObjectsByType<Movement>()) player.ServerMoveOutOf(solids);
        return copy;
    }

    // What something that was spawned during the match is made from
    public static NetworkObject PrefabOf(NetworkObject thing) =>
        thing.NetworkManager.NetworkConfig.Prefabs.NetworkPrefabOverrideLinks.TryGetValue(thing.PrefabIdHash, out NetworkPrefab prefab) && prefab.Prefab != null ? prefab.Prefab.GetComponent<NetworkObject>() : null;

    // The ones in the scene don't know their prefab, but it has the same mesh
    private static NetworkObject PropPrefab(NetworkObject thing)
    {
        if (!thing.TryGetComponent(out SizeModifiable _) || thing.GetComponents<NetworkBehaviour>().Length != 1) return null;   // only plain objects
        MeshFilter look = thing.GetComponentInChildren<MeshFilter>();
        if (look == null || look.sharedMesh == null) return null;
        foreach (NetworkPrefab prefab in thing.NetworkManager.NetworkConfig.Prefabs.Prefabs)
        {
            if (prefab.Prefab == null || !prefab.Prefab.TryGetComponent(out SizeModifiable _)) continue;
            MeshFilter its = prefab.Prefab.GetComponentInChildren<MeshFilter>(true);
            if (its != null && its.sharedMesh == look.sharedMesh && prefab.Prefab.GetComponents<NetworkBehaviour>().Length == 1) return prefab.Prefab.GetComponent<NetworkObject>();
        }
        return null;
    }

    // "Low Wall 2" is a low wall
    public static string NiceName(string name)
    {
        int end = name.IndexOf('(');
        if (end > 0) name = name.Substring(0, end);
        return name.TrimEnd(' ', '0', '1', '2', '3', '4', '5', '6', '7', '8', '9').ToLowerInvariant();
    }
}
