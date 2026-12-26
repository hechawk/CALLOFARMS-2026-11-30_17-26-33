using Unity.Netcode;
using UnityEngine;

// The Dog Tracker arm: gives its player a dog, and a new one a while after it's killed. The server decides.
// Does nothing for players without a Dog Tracker power.
public class PlayerDog : NetworkBehaviour
{
    private readonly NetworkVariable<byte> percent = new(100);

    private PlayerNetwork net;
    private PlayerBody body;
    private PlayerLoadout loadout;
    private PowerController powers;
    private Movement movement;
    private Health health;
    private bool searched;

    // Server only
    private Dog dog;
    private bool hadDog;
    private float newDogAt;

    public DogUnleashEffect Settings { get; private set; }
    public int Slot { get; private set; } = -1;   // the power slot the dog is on, or -1
    public float Worn => 1f - percent.Value / 100f;

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        body = GetComponent<PlayerBody>();
        loadout = GetComponent<PlayerLoadout>();
        powers = GetComponent<PowerController>();
        movement = GetComponent<Movement>();
        health = GetComponent<Health>();
    }

    private void FindDog()
    {
        searched = true;
        for (int slot = 0; slot < 4; slot++)
        {
            Power power = PowerController.PowerAt(slot < 2 ? loadout.leftArm : loadout.rightArm, slot % 2);
            if (power == null || power.effects == null) continue;
            foreach (PowerEffect effect in power.effects)
                if (effect is DogUnleashEffect unleash) { Settings = unleash; Slot = slot; return; }
        }
    }

    private void Update()
    {
        if (IsSpawned && !searched && body.Applied) FindDog();
    }

    // ---------------- Server ----------------

    // False if there's no dog, or it's loose already
    public bool ServerUnleash() => dog != null && dog.IsSpawned && dog.ServerSetLoose(true);

    // False if there's no dog, or it's here already
    public bool ServerWhistle() => dog != null && dog.IsSpawned && dog.ServerSetLoose(false);

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned || Settings == null) return;

        if (dog != null && dog.IsSpawned) { percent.Value = (byte)Mathf.CeilToInt(dog.Strength * 100f); return; }

        if (hadDog)   // killed, or fell off the map
        {
            hadDog = false;
            dog = null;
            percent.Value = 100;
            float wait = powers.CooldownFor(Settings.newDogTime);
            newDogAt = Time.time + wait;
            net.BroadcastEvent(PlayerEvent.PowerUsed, new Vector3(Slot, wait, 0f));   // countdown on the HUD
        }
        if (Time.time >= newDogAt && CanBeJoined) ServerSpawn();
    }

    // Standing somewhere a dog can stand too
    public bool CanBeJoined => !health.IsDead && movement.CanAct && movement.Grounded && !movement.Pulled;

    private void ServerSpawn()
    {
        dog = Instantiate(Settings.prefab, Dog.SpotBeside(transform, Slot / 2, Settings), Quaternion.Euler(0f, transform.eulerAngles.y, 0f));
        dog.ServerSetUp(this, transform.lossyScale.y);
        dog.NetworkObject.SpawnWithOwnership(OwnerClientId);   // so it goes away if the player leaves
        hadDog = true;
    }

    public override void OnNetworkDespawn()
    {
        if (IsServer && dog != null && dog.IsSpawned && !NetworkManager.ShutdownInProgress) dog.NetworkObject.Despawn();
    }
}
