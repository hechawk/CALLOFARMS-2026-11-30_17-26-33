using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// The lightsaber on its way there and back. The server moves it and decides who it cuts: everyone once on the way out and once on the way back.
[DefaultExecutionOrder(1000)]
public class ThrownSaber : NetworkBehaviour
{
    [Tooltip("Spins around its Y axis")]
    [SerializeField] private Transform model;
    [Tooltip("Degrees per second")]
    [SerializeField] private float spin = 1500f;

    private SizeModifiable size;
    private Tempo tempo;

    // Server only
    private SaberThrowEffect settings;
    private PlayerNetwork owner;
    private PlayerSaber saber;
    private Movement ownerMovement;
    private Health ownerHealth;
    private int slot;
    private Vector3 direction, lastPosition;
    private float flown, backFor, range;
    private bool returning;
    private readonly HashSet<IDamageable> cut = new();

    private static readonly Collider[] near = new Collider[64];

    // Every client
    private PlayerHeldItems items;
    private const int Hand = 1;

    private void Awake()
    {
        size = GetComponent<SizeModifiable>();
        tempo = GetComponent<Tempo>();
        lastPosition = transform.position;
    }

    // ---------------- Server ----------------

    public void ServerThrow(SaberThrowEffect effect, PowerContext ctx, PlayerSaber from)
    {
        settings = effect;
        owner = ctx.net;
        saber = from;
        ownerMovement = owner.GetComponent<Movement>();
        ownerHealth = owner.GetComponent<Health>();
        slot = ctx.slot;
        direction = ctx.aim.normalized;
        range = effect.range * Mathf.Max(0.5f, ctx.UserSize);
        lastPosition = transform.position;
        size.ServerStartAt(ctx.UserSize);
        NetworkObject.SpawnWithOwnership(ctx.ownerClientId);   // so it goes away if the player leaves
        saber.Thrown = this;
    }

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned) return;
        lastPosition = transform.position;
        if (owner == null || !owner.IsSpawned || ownerHealth.IsDead) { NetworkObject.Despawn(); return; }
        if (tempo.Stopped || ownerMovement.Stopped) return;

        float time = tempo.Pace * Time.fixedDeltaTime;
        if (returning) FlyBack(time);
        else FlyOut(time);
        if (IsSpawned) Cut();
    }

    private void FlyOut(float time)
    {
        float step = settings.speed * time;
        int walls = ~((1 << owner.gameObject.layer) | (1 << 2));
        // Turns around at walls, but passes players and whatever they've placed
        bool blocked = Physics.SphereCast(transform.position, 0.12f, direction, out RaycastHit hit, step, walls, QueryTriggerInteraction.Ignore)
            && (hit.collider.GetComponentInParent<IDamageable>() == null || hit.collider.GetComponentInParent<PlacedShield>() != null);
        if (blocked || flown >= range)
        {
            returning = true;
            cut.Clear();
            return;
        }
        transform.position += direction * step;
        flown += step;
    }

    private void FlyBack(float time)
    {
        backFor += time;
        Vector3 to = ownerMovement.transform.position + Vector3.up * (0.3f * owner.transform.lossyScale.y) - transform.position;
        float step = settings.returnSpeed * time;
        if (to.magnitude <= step + 0.6f * owner.transform.lossyScale.x || backFor > 3f) { NetworkObject.Despawn(); return; }
        direction = to.normalized;
        transform.position += direction * step;
    }

    private void Cut()
    {
        bool dealt = false;
        int count = Physics.OverlapSphereNonAlloc(transform.position, settings.radius * size.Shown, near, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            var target = near[i].GetComponentInParent<IDamageable>();
            if (target == null || near[i].transform.IsChildOf(owner.transform) || cut.Contains(target)) continue;
            Vector3 point = near[i].bounds.ClosestPoint(transform.position);
            if (!SwingEffect.IsClear(transform.position, point, near[i])) continue;
            cut.Add(target);
            dealt |= target.ServerTakeDamage(new DamageInfo
            {
                amount = Mathf.Max(1, Mathf.RoundToInt(settings.damage * size.Current.Value)),
                attackerClientId = OwnerClientId,
                hitPoint = transform.position,
                from = transform.position - direction * 3f,
                shot = true
            });
        }
        if (dealt) owner.BroadcastEvent(PlayerEvent.Hit, transform.position);
    }

    // ---------------- Every client ----------------

    public override void OnNetworkSpawn()
    {
        if (owner != null) items = owner.GetComponent<PlayerHeldItems>();
        else
            foreach (NetworkObject obj in NetworkManager.SpawnManager.SpawnedObjectsList)
                if (obj.IsPlayerObject && obj.OwnerClientId == OwnerClientId) items = obj.GetComponent<PlayerHeldItems>();
        if (items != null) items.SetAway(Hand, true);
    }

    public override void OnNetworkDespawn()
    {
        if (items != null) items.SetAway(Hand, false);
        if (!IsServer || owner == null) return;
        saber.Thrown = null;
        if (owner.IsSpawned) owner.GetComponent<PowerController>().ServerStartCooldown(slot);   // not when the match ends or they leave
    }

    private void LateUpdate()
    {
        if (!IsSpawned) return;
        if (!tempo.Stopped) model.Rotate(0f, spin * tempo.Pace * Time.deltaTime, 0f, Space.Self);

        // The server moves it in physics steps, so there it's shown gliding from one to the next
        if (IsServer) model.position = Vector3.Lerp(lastPosition, transform.position, Mathf.Clamp01((Time.time - Time.fixedTime) / Time.fixedDeltaTime));
    }
}
