using Unity.Netcode;
using UnityEngine;

public class PlayerBody : NetworkBehaviour
{
    public NetworkVariable<Loadout> loadout = new(); // only the server can write it

    [SerializeField] private PlayerLoadout playerLoadout;
    [SerializeField] private BodyPartLibrary library;

    [Tooltip("Camera, AudioListener, PlayerInput, your controller script. Only enabled for the owner.")]
    [SerializeField] private Behaviour[] ownerOnly;

    private bool spawned, started, applied;

    public bool Applied => applied;

    public override void OnNetworkSpawn()
    {
        foreach (var b in ownerOnly)
            if (b != null) b.enabled = IsOwner;

        loadout.OnValueChanged += OnLoadoutChanged;
        spawned = true;
        TryApply();
    }

    public override void OnNetworkDespawn()
    {
        loadout.OnValueChanged -= OnLoadoutChanged;
    }

    private void Start()
    {
        started = true; // ModularCharacter may need its own Start to have run first
        TryApply();
    }

    private void OnLoadoutChanged(Loadout previous, Loadout current) => TryApply();

    private void TryApply()
    {
        if (applied || !spawned || !started || !loadout.Value.isSet) return;
        applied = true;
        playerLoadout.Apply(loadout.Value, library);
    }

    public Loadout FillMissing(Loadout l) => library.FillMissing(l);

    public void PrepareServer(Loadout l)
    {
        playerLoadout.SetParts(l, library);
    }
}