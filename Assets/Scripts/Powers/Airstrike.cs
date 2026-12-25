using Unity.Netcode;
using UnityEngine;

// The marker of an airstrike. The server drops the missiles; every client sees the marker turn.
public class Airstrike : NetworkBehaviour
{
    [SerializeField] private Transform ring;
    [SerializeField] private float turnSpeed = 60f;

    private Tempo tempo;

    private void Awake() => tempo = GetComponent<Tempo>();

    // Server only
    private AirstrikeEffect settings;
    private PlayerNetwork owner;
    private ulong ownerId;
    private float age, nextLaunch;
    private int launched;

    public void ServerStart(AirstrikeEffect effect, PowerContext ctx)
    {
        settings = effect;
        owner = ctx.net;
        ownerId = ctx.ownerClientId;
        nextLaunch = Mathf.Max(0f, effect.warning - effect.height / effect.missile.speed);   // they need time to come down
    }

    private void Update()
    {
        ring.Rotate(0f, turnSpeed * tempo.Pace * Time.deltaTime, 0f, Space.Self);
        if (!IsServer || !IsSpawned || settings == null) return;

        age += Time.deltaTime * tempo.Pace;
        while (launched < settings.missiles && age >= nextLaunch)
        {
            Launch();
            launched++;
            nextLaunch += settings.interval;
        }
        if (launched >= settings.missiles && age >= nextLaunch + settings.height / settings.missile.speed) NetworkObject.Despawn();
    }

    private void Launch()
    {
        Vector2 offset = launched == 0 ? Vector2.zero : Random.insideUnitCircle * settings.radius;
        SpawnProjectileEffect.Launch(settings.missile, new PowerContext
        {
            net = owner,
            ownerClientId = ownerId,
            origin = transform.position + new Vector3(offset.x, settings.height, offset.y),
            aim = Vector3.down
        }, 1f);
    }
}
