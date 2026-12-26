using Unity.Netcode;
using UnityEngine;

// A turret standing on the ground. The server picks targets and shoots; every client turns it by itself.
// Its health and size belong to the player who put it there (PlayerTurret), so they stay with it when it's called back.
public class Turret : NetworkBehaviour, IDamageable, ISizeChangeable, ICopyable
{
    [Tooltip("Turns towards its target. Its barrels point along Z.")]
    [SerializeField] private Transform head;
    [SerializeField] private Transform muzzle;
    [SerializeField] private Collider[] solids;

    [Header("Looks")]
    [SerializeField] private ParticleSystem flash;
    [Tooltip("While it's nearly broken")]
    [SerializeField] private ParticleSystem smoke;
    [SerializeField] private ParticleSystem debris;
    [SerializeField] private PowerBeam tracerPrefab;
    [Tooltip("Which of the head's materials is the eye. It's red for everyone but the owner.")]
    [SerializeField] private int eyeMaterial;
    [SerializeField] private Color enemyEye = Color.red;

    private readonly NetworkVariable<float> size = new(1f);
    private readonly NetworkVariable<bool> returning = new();
    private readonly NetworkVariable<NetworkObjectReference> carrier = new();
    private readonly NetworkVariable<NetworkObjectReference> target = new();
    private readonly NetworkVariable<float> turnSpeed = new();
    private readonly NetworkVariable<byte> copyPercent = new();   // a copy has its own health. 0 = it isn't one.

    private TurretPlaceEffect settings;   // server only
    private float copyStrength;           // server only

    private PlayerTurret owner;     // on every client, once it's known
    private TurretGun gun;          // server only
    private SmoothSize shown;
    private PowerBeam tracer;
    private Tempo tempo;
    private float clock;            // for looking around
    private float returnedPart;     // 0 = just called, 1 = in the hand
    private readonly Footing footing = new();

    private const float FiringAngle = 6f;
    private const float SmokeBelow = 0.4f;
    private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

    private void Awake() => tempo = GetComponent<Tempo>();

    // ---------------- Server ----------------

    public void ServerSetUp(PlayerTurret player, TurretPlaceEffect effect, float startSize)
    {
        settings = effect;
        turnSpeed.Value = effect.turnSpeed;
        gun = new TurretGun(effect, player.GetComponent<PlayerNetwork>());
        carrier.Value = player.NetworkObject;
        size.Value = startSize;
        owner = player;
    }

    private bool IsCopy => copyPercent.Value > 0;
    private float Worn => IsCopy ? 1f - copyPercent.Value / 100f : owner.Worn;

    public string CopyName => returning.Value ? null : "turret";

    public CopyRecipe ServerCopy()
    {
        TurretPlaceEffect effect = settings;
        NetworkObject prefab = Copies.PrefabOf(NetworkObject);
        float was = size.Value;
        return (by, ground, facing) => Copies.Spawn(prefab, by, ground, facing, o =>
        {
            var copy = o.GetComponent<Turret>();
            copy.ServerSetUp(by.GetComponent<PlayerTurret>(), effect, was);
            copy.copyStrength = 1f;
            copy.copyPercent.Value = 100;
        });
    }

    public void ServerSetSize(float value) => size.Value = value;
    public void ServerReturn() => returning.Value = true;

    public bool ServerTakeDamage(in DamageInfo info)
    {
        if (!IsServer || !IsSpawned || returning.Value || owner == null) return false;
        if (!IsCopy) return owner.ServerDamagePlaced(this, info);
        if (info.amount <= 0 || info.attackerClientId == OwnerClientId || PlayerTeam.IsFriendly(info.attackerClientId, owner)) return false;
        copyStrength -= info.amount / (settings.health * size.Value);
        if (copyStrength <= 0f) NetworkObject.Despawn();
        else copyPercent.Value = (byte)Mathf.Max(1, Mathf.CeilToInt(copyStrength * 100f));
        return true;
    }

    public void ServerChangeScale(in SizeInfo info)
    {
        if (!IsServer || owner == null) return;
        if (IsCopy) size.Value = info.Apply(size.Value);
        else owner.ServerResize(info);
    }

    private void FixedUpdate()
    {
        if (!IsSpawned || returning.Value || tempo.Stopped) return;
        footing.Step(transform, 0.3f, 0.05f, false);   // every client works this out by itself, from the same buildings
        if (IsServer && transform.position.y < -40f) NetworkObject.Despawn();
        if (!IsServer || gun == null || !IsSpawned) return;

        gun.Advance(Time.fixedDeltaTime * tempo.Pace);
        bool found = gun.Track(head.position, head.forward, 180f, this);
        if (target.Value.TryGet(out NetworkObject current) != found || (found && current != TargetObject))
            target.Value = found ? new NetworkObjectReference(TargetObject) : default;
        if (!found || Vector3.Angle(head.forward, gun.AimPoint - head.position) > FiringAngle) return;
        if (gun.TryFire(settings.fireInterval)) ShotRpc(gun.Shoot(head.position, head.forward, size.Value, this));
    }

    private NetworkObject TargetObject => gun.Target.GetComponent<NetworkObject>();

    // ---------------- Every client ----------------

    public override void OnNetworkSpawn()
    {
        shown.Set(size.Value);
        transform.localScale = Vector3.one * size.Value;
        if (IsOwner) return;
        var block = new MaterialPropertyBlock();
        block.SetColor(BaseColor, enemyEye);
        head.GetComponentInChildren<Renderer>().SetPropertyBlock(block, eyeMaterial);
    }

    private void Update()
    {
        if (!IsSpawned) return;
        if (owner == null && carrier.Value.TryGet(out NetworkObject player)) owner = player.GetComponent<PlayerTurret>();
        if (owner == null || (owner.Settings == null && !IsCopy)) return;

        shown.MoveTowards(size.Value);
        transform.localScale = Vector3.one * (shown.Shown * Mathf.Lerp(1f, 0.5f, returnedPart));
        if (returning.Value) { FlyBack(); return; }

        Turn();
        bool smoking = 1f - Worn < SmokeBelow;
        if (smoking && !smoke.isEmitting) smoke.Play();
        else if (!smoking && smoke.isEmitting) smoke.Stop();
    }

    private void Turn()
    {
        Vector3 towards;
        float speed = turnSpeed.Value * tempo.Pace;
        clock += Time.deltaTime * tempo.Pace;
        if (target.Value.TryGet(out NetworkObject enemy))
            towards = (IsServer && gun.Target != null ? gun.AimPoint : enemy.transform.position) - head.position;
        else
        {
            towards = Quaternion.AngleAxis(Mathf.Sin(clock * 0.8f) * 50f, transform.up) * transform.forward;   // looking around
            speed *= 0.4f;
        }
        if (towards.sqrMagnitude > 0.001f)
            head.rotation = Quaternion.RotateTowards(head.rotation, Quaternion.LookRotation(towards), speed * Time.deltaTime);
    }

    private void FlyBack()
    {
        foreach (Collider solid in solids) solid.enabled = false;
        Vector3 hand = owner.HandPosition;
        float left = Vector3.Distance(transform.position, hand), step = owner.Settings.returnSpeed * tempo.Pace * Time.deltaTime;
        returnedPart = Mathf.Clamp01(Mathf.Max(returnedPart, 1f - left / 4f));   // shrinks over the last metres
        transform.position = Vector3.MoveTowards(transform.position, hand, step);
        transform.Rotate(0f, 720f * tempo.Pace * Time.deltaTime, 0f, Space.World);
        if (IsServer && left <= step + 0.3f) NetworkObject.Despawn();
    }

    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Unreliable)]
    private void ShotRpc(Vector3 end)
    {
        if (returning.Value) return;
        flash.Play();
        if (tracer == null) tracer = Instantiate(tracerPrefab);
        tracer.Fire(() => muzzle != null ? muzzle.position : end, end);
    }

    public override void OnNetworkDespawn()
    {
        if (tracer != null) Destroy(tracer.gameObject);
        if (returning.Value) return;
        if (NetworkManager.ShutdownInProgress || MatchManager.Instance == null || MatchManager.Instance.State.Value != MatchState.Running) return;
        foreach (MeshRenderer part in GetComponentsInChildren<MeshRenderer>()) Debris.Spawn(debris, part);
    }
}
