using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// The parts of the map that Mr. Hammer can break. The server keeps the list of broken ones; everyone hides those.
// They come back after a while. Add new walls to Pieces to make them breakable.
public class DestructibleMap : NetworkBehaviour
{
    public static DestructibleMap Instance { get; private set; }

    [Tooltip("Leave out the floor and the outer walls")]
    [SerializeField] private Collider[] pieces;
    [Tooltip("Seconds until a broken piece returns")]
    [SerializeField] private float returnTime = 20f;
    [SerializeField] private ParticleSystem debris;

    private readonly NetworkList<int> broken = new();   // positions in Pieces

    private readonly Dictionary<Collider, int> indexOf = new();
    private readonly Dictionary<int, float> returnAt = new();   // server only
    private readonly List<int> due = new();
    private Renderer[] renderers;
    private bool[] hidden;

    private void Awake()
    {
        renderers = new Renderer[pieces.Length];
        hidden = new bool[pieces.Length];
        for (int i = 0; i < pieces.Length; i++)
        {
            if (pieces[i] == null) continue;
            indexOf[pieces[i]] = i;
            renderers[i] = pieces[i].GetComponent<Renderer>();
        }
    }

    public override void OnNetworkSpawn()
    {
        Instance = this;
        broken.OnListChanged += OnBrokenChanged;
        Refresh(false);   // someone joining late doesn't see old pieces break again
    }

    public override void OnNetworkDespawn()
    {
        if (Instance == this) Instance = null;
        broken.OnListChanged -= OnBrokenChanged;
    }

    // For copies of a piece. -1 = it isn't one.
    public int IndexOf(Collider piece) => indexOf.TryGetValue(piece, out int i) ? i : -1;
    public Collider Piece(int index) => pieces[index];

    public bool CanBreak(Collider piece) => indexOf.TryGetValue(piece, out int i) && !hidden[i];

    public void ServerBreak(Collider piece)
    {
        if (!IsServer || !CanBreak(piece)) return;
        int i = indexOf[piece];
        returnAt[i] = Time.time + returnTime;
        broken.Add(i);
    }

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned || returnAt.Count == 0) return;

        due.Clear();
        foreach (var pair in returnAt)
            if (Time.time >= pair.Value) due.Add(pair.Key);

        foreach (int i in due)
        {
            // Not while someone stands there
            Bounds space = renderers[i].bounds;
            if (Physics.CheckBox(space.center, space.extents, Quaternion.identity, LayerMask.GetMask("Player"), QueryTriggerInteraction.Ignore))
            {
                returnAt[i] = Time.time + 0.5f;
                continue;
            }
            returnAt.Remove(i);
            broken.Remove(i);
        }
    }

    private void OnBrokenChanged(NetworkListEvent<int> change) => Refresh(true);

    private void Refresh(bool effects)
    {
        for (int i = 0; i < pieces.Length; i++)
        {
            bool hide = broken.Contains(i);
            if (hide == hidden[i] || pieces[i] == null) continue;
            hidden[i] = hide;
            if (hide && effects) Debris.Spawn(debris, renderers[i]);
            pieces[i].enabled = !hide;
            renderers[i].enabled = !hide;
        }
    }
}
