using Unity.Netcode;
using UnityEngine;

// A copy of a part of the map, made with a Cloning Device. It stands on its pivot. Every client builds it from the real one, which is always there, even while it's broken.
public class ClonedObject : NetworkBehaviour, ICopyable
{
    [SerializeField] private MeshFilter mesh;
    [SerializeField] private MeshRenderer look;
    [SerializeField] private MeshCollider solid;

    private readonly NetworkVariable<int> piece = new(-1);
    private readonly Footing footing = new();

    public static CopyRecipe Recipe(ClonedObject prefab, int index, float size, float turned) => (by, ground, facing) =>
    {
        // Its near side where they point, so a big one isn't on top of them
        Quaternion rotation = facing * Quaternion.Euler(0f, turned, 0f);
        Bounds space = Space(DestructibleMap.Instance.Piece(index), out _, out _, out _);
        Vector3 away = Quaternion.Inverse(rotation) * (facing * Vector3.forward);
        float depth = (Mathf.Abs(away.x) * space.extents.x + Mathf.Abs(away.z) * space.extents.z) * size;
        return Copies.Solid(Copies.Spawn(prefab.GetComponent<NetworkObject>(), by, ground + facing * Vector3.forward * depth, rotation, o =>
        {
            o.GetComponent<ClonedObject>().piece.Value = index;
            o.GetComponent<SizeModifiable>().ServerStartAt(size);
        }));
    };

    public string CopyName => piece.Value < 0 ? null : Copies.NiceName(DestructibleMap.Instance.Piece(piece.Value).name);
    public CopyRecipe ServerCopy() => Recipe(Copies.PrefabOf(NetworkObject).GetComponent<ClonedObject>(), piece.Value, GetComponent<SizeModifiable>().Current.Value, 0f);

    // How big the real one is at its normal size, seen from its own direction, and where its mesh goes in a copy standing on its pivot
    private static Bounds Space(Collider real, out Vector3 position, out Quaternion rotation, out Vector3 scale)
    {
        float size = real.TryGetComponent(out SizeModifiable resized) ? resized.Shown : 1f;
        rotation = Quaternion.Inverse(Quaternion.Euler(0f, real.transform.eulerAngles.y, 0f)) * real.transform.rotation;
        scale = real.transform.lossyScale / size;

        Bounds inside = ((MeshCollider)real).sharedMesh.bounds, space = default;
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = rotation * Vector3.Scale(scale, inside.center + Vector3.Scale(inside.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1)));
            if (i == 0) space = new Bounds(corner, Vector3.zero);
            else space.Encapsulate(corner);
        }
        position = -new Vector3(space.center.x, space.min.y, space.center.z);
        return space;
    }

    public override void OnNetworkSpawn()
    {
        Collider real = DestructibleMap.Instance.Piece(piece.Value);
        Space(real, out Vector3 position, out Quaternion rotation, out Vector3 scale);
        Transform part = mesh.transform;
        part.localPosition = position;
        part.localRotation = rotation;
        part.localScale = scale;
        mesh.sharedMesh = solid.sharedMesh = ((MeshCollider)real).sharedMesh;   // the renderer's own can be a batch of the whole map
        look.sharedMaterials = real.GetComponent<Renderer>().sharedMaterials;
    }

    private void FixedUpdate()
    {
        if (!IsSpawned) return;
        footing.Step(transform, 0.3f, 0.05f, false);   // every client works this out by itself, from the same buildings
        if (IsServer && transform.position.y < -40f) NetworkObject.Despawn();
    }
}
