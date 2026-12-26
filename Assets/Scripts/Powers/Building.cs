using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// Something Mr. Hammer built. It stands on its pivot, with the near side at the pivot and the rest in front of it.
public class Building : NetworkBehaviour, ICopyable
{
    // Oldest first
    public static readonly List<Building> All = new();

    [Tooltip("Grows out of the ground. Only looks: the colliders are there at once.")]
    [SerializeField] private Transform look;
    [SerializeField] private Collider[] solids;
    [Tooltip("The space it needs, seen from the pivot")]
    [SerializeField] private Bounds space;
    [SerializeField] private float growTime = 0.35f;
    [SerializeField] private ParticleSystem debris;

    private float grown;
    private SizeModifiable size;
    private float pushedAt = 1f;

    private void Awake() => size = GetComponent<SizeModifiable>();

    public Bounds Space => space;

    public string CopyName => Copies.NiceName(name);

    public CopyRecipe ServerCopy()
    {
        NetworkObject prefab = Copies.PrefabOf(NetworkObject);
        float was = size.Current.Value;
        return (by, ground, facing) => Copies.Solid(Copies.Spawn(prefab, by, ground, facing, o => o.GetComponent<SizeModifiable>().ServerStartAt(was)));
    }

    // Part of the world to stand on and put things on, unlike players, projectiles and other placed things
    public static bool IsScenery(Collider collider)
    {
        var thing = collider.GetComponentInParent<NetworkObject>();
        return thing == null || thing.TryGetComponent(out Building _) || thing.TryGetComponent(out ClonedObject _);
    }

    public override void OnNetworkSpawn()
    {
        All.Add(this);
        look.localScale = new Vector3(1f, 0f, 1f);
    }

    public override void OnNetworkDespawn()
    {
        All.Remove(this);
        if (NetworkManager.ShutdownInProgress || MatchManager.Instance == null || MatchManager.Instance.State.Value != MatchState.Running) return;
        foreach (Renderer part in look.GetComponentsInChildren<Renderer>()) Debris.Spawn(debris, part);
    }

    private void Update()
    {
        if (IsServer && IsSpawned && size.Shown != pushedAt)
        {
            if (size.Shown > pushedAt) ServerPushPlayersOut();
            pushedAt = size.Shown;
        }
        if (grown >= 1f) return;
        grown = Mathf.MoveTowards(grown, 1f, Time.deltaTime / growTime);
        float back = grown - 1f;   // overshoots a little, then settles
        look.localScale = new Vector3(1f, 1f + 2.7f * back * back * back + 1.7f * back * back, 1f);
    }

    // Nobody may end up inside a wall
    public void ServerPushPlayersOut()
    {
        Physics.SyncTransforms();
        foreach (Movement player in FindObjectsByType<Movement>()) player.ServerMoveOutOf(solids);
    }
}
