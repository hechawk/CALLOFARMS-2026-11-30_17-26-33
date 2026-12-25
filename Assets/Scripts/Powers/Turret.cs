using Unity.Netcode;
using UnityEngine;

// A turret standing on the ground. The server picks targets and shoots; every client turns it by itself.
// Its health and size belong to the player who put it there (PlayerTurret), so they stay with it when it's called back.
public class Turret : NetworkBehaviour, IDamageable, ISizeChangeable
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

    private PlayerTurret owner;     // on every client, once it's known
    private TurretGun gun;          // server only
    private SmoothSize shown;
    private PowerBeam tracer;
    private float returnedPart;     // 0 = just called, 1 = in the hand
    private float fallSpeed;

    private const float FiringAngle = 6f;
    private const float SmokeBelow = 0.4f;
    private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

    // ---------------- Server ----------------

    public void ServerSetUp(PlayerTurret player, TurretPlaceEffect settings, float startSize)
    {
        gun = new TurretGun(settings, player.GetComponent<PlayerNetwork>());
        carrier.Value = player.NetworkObject;
        size.Value = startSize;
        owner = player;
    }

    public void ServerSetSize(float value) => size.Value = value;
    public void ServerReturn() => returning.Value = true;

    public bool ServerTakeDamage(in DamageInfo info) => IsServer && !returning.Value && owner != null && owner.ServerDamagePlaced(this, info);

    public void ServerChangeScale(in SizeInfo info)
    {
        if (IsServer && owner != null) owner.ServerResize(info);
    }

    private void FixedUpdate()
    {
        if (!IsSpawned || returning.Value) return;
        Fall();
        if (!IsServer || gun == null || !IsSpawned) return;

        bool found = gun.Track(head.position, head.forward, 180f, this);
        if (target.Value.TryGet(out NetworkObject current) != found || (found && current != TargetObject))
            target.Value = found ? new NetworkObjectReference(TargetObject) : default;
        if (!found || Vector3.Angle(head.forward, gun.AimPoint - head.position) > FiringAngle) return;
        if (gun.TryFire(owner.Settings.fireInterval)) ShotRpc(gun.Shoot(head.position, head.forward, size.Value, this));
    }

    private NetworkObject TargetObject => gun.Target.GetComponent<NetworkObject>();

    // What it stands on, and where on it: a building can change size
    private Transform floor;
    private Matrix4x4 floorPlace;
    private Vector3 floorSpot;

    // If whatever it stands on is gone. Every client works this out by itself, from the same buildings.
    private void Fall()
    {
        if (floor != null && floor.localToWorldMatrix != floorPlace)
        {
            transform.position = floor.TransformPoint(floorSpot);
            Physics.SyncTransforms();
        }

        float step = fallSpeed * Time.fixedDeltaTime;
        if (PlaceObjectEffect.TryHit(transform.position + Vector3.up * 0.3f, Vector3.down, 0.35f + step, out RaycastHit ground))
        {
            if (fallSpeed > 0f) transform.position = ground.point;
            fallSpeed = 0f;
            floor = ground.collider.transform;
            floorPlace = floor.localToWorldMatrix;
            floorSpot = floor.InverseTransformPoint(ground.point);
            return;
        }
        floor = null;
        fallSpeed += 20f * Time.fixedDeltaTime;
        transform.position += Vector3.down * step;
        if (IsServer && transform.position.y < -40f) NetworkObject.Despawn();
    }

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
        if (owner == null || owner.Settings == null) return;

        shown.MoveTowards(size.Value);
        transform.localScale = Vector3.one * (shown.Shown * Mathf.Lerp(1f, 0.5f, returnedPart));
        if (returning.Value) { FlyBack(); return; }

        Turn();
        bool smoking = 1f - owner.Worn < SmokeBelow;
        if (smoking && !smoke.isEmitting) smoke.Play();
        else if (!smoking && smoke.isEmitting) smoke.Stop();
    }

    private void Turn()
    {
        Vector3 towards;
        float speed = owner.Settings.turnSpeed;
        if (target.Value.TryGet(out NetworkObject enemy))
            towards = (IsServer && gun.Target != null ? gun.AimPoint : enemy.transform.position) - head.position;
        else
        {
            towards = Quaternion.AngleAxis(Mathf.Sin(Time.time * 0.8f) * 50f, transform.up) * transform.forward;   // looking around
            speed *= 0.4f;
        }
        if (towards.sqrMagnitude > 0.001f)
            head.rotation = Quaternion.RotateTowards(head.rotation, Quaternion.LookRotation(towards), speed * Time.deltaTime);
    }

    private void FlyBack()
    {
        foreach (Collider solid in solids) solid.enabled = false;
        Vector3 hand = owner.HandPosition;
        float left = Vector3.Distance(transform.position, hand), step = owner.Settings.returnSpeed * Time.deltaTime;
        returnedPart = Mathf.Clamp01(Mathf.Max(returnedPart, 1f - left / 4f));   // shrinks over the last metres
        transform.position = Vector3.MoveTowards(transform.position, hand, step);
        transform.Rotate(0f, 720f * Time.deltaTime, 0f, Space.World);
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
