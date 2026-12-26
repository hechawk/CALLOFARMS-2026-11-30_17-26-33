using Unity.Netcode;
using UnityEngine;

// The hook while it's out of the hand. The server flies it and does the pulling; every client draws the hook and its rope.
[DefaultExecutionOrder(1000)]   // after the camera and animations have moved the hand
public class GrappleHook : NetworkBehaviour
{
    private enum Phase { Flying, Hooked, PullingSelf, PullingTarget, Returning }

    [SerializeField] private Transform model;
    [SerializeField] private Transform ropeEnd;
    [SerializeField] private LineRenderer rope;

    private readonly NetworkVariable<byte> ownerSlot = new();
    private readonly NetworkVariable<NetworkObjectReference> hookedPlayer = new();
    private readonly NetworkVariable<Vector3> hookedOffset = new();

    private SizeModifiable size;
    private Tempo tempo;
    private float ropeWidth;

    private void Awake()
    {
        size = GetComponent<SizeModifiable>();
        tempo = GetComponent<Tempo>();
        ropeWidth = rope.widthMultiplier;
    }

    // Server only
    private GrappleThrowEffect settings;
    private PlayerNetwork owner;
    private Movement ownerMovement;
    private Health ownerHealth;
    private Phase phase;
    private Vector3 direction;
    private float flown, phaseTime, blockedTime, closest;
    private Vector3 surface;              // which way the wall it's in faces
    private Movement target;              // the player it's in, or null
    private Health targetHealth;
    private bool jumpReleased;            // jump has to be pressed during the pull, not held from before

    private static readonly RaycastHit[] hits = new RaycastHit[16];
    private const float BlockedTime = 0.3f;
    private const float MaxPullTime = 4f;

    // ---------------- Server: what the powers call ----------------

    public void ServerThrow(GrappleThrowEffect effect, PowerContext ctx)
    {
        settings = effect;
        owner = ctx.net;
        ownerMovement = owner.GetComponent<Movement>();
        ownerHealth = owner.GetComponent<Health>();
        direction = ctx.aim.normalized;
        ownerSlot.Value = (byte)ctx.slot;
        size.ServerStartAt(ctx.UserSize);
        NetworkObject.SpawnWithOwnership(ctx.ownerClientId);   // so it goes away if the player leaves
        owner.Hook = this;
        owner.ServerInputProcessed += OnOwnerInput;
    }

    public bool ServerPullSelf()
    {
        if (phase != Phase.Hooked || !ownerMovement.ServerPull(this, PullSelfTo(), settings.pullSelfSpeed)) return false;
        jumpReleased = false;
        Enter(Phase.PullingSelf);
        return true;
    }

    public bool ServerPullTargetOrReturn()
    {
        if (phase == Phase.Returning) return false;
        if (phase == Phase.Hooked && target != null && target.ServerPull(this, PullTargetTo(), settings.pullEnemySpeed)) Enter(Phase.PullingTarget);
        else ServerReturn();
        return true;
    }

    // ---------------- Server: rules ----------------

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned || tempo.Stopped || ownerMovement.Stopped || (target != null && target.Stopped)) return;
        if (owner == null || !owner.IsSpawned || ownerHealth.IsDead) { NetworkObject.Despawn(); return; }

        phaseTime += Time.fixedDeltaTime;
        if (phase == Phase.Flying) { Fly(); return; }
        if (phase == Phase.Returning) { FlyBack(); return; }

        // Someone who dies, leaves, goes underground or turns into a missile slips off the hook
        bool lostTarget = targetHealth is not null && (targetHealth == null || targetHealth.IsDead || target.Transformed || target.Waiting);
        if (lostTarget || !ownerMovement.CanAct) { ServerReturn(); return; }
        if (target != null) transform.position = target.transform.position + hookedOffset.Value;
        if (Vector3.Distance(owner.transform.position, transform.position) > settings.maxRope) { ServerReturn(); return; }

        if (phase == Phase.Hooked)
        {
            if (phaseTime > (target != null ? settings.holdPlayer : settings.holdWall)) ServerReturn();
        }
        else if (phase == Phase.PullingSelf) PullSelf();
        else PullTarget();
    }

    private void Fly()
    {
        float step = Mathf.Min(settings.speed * tempo.Pace * Time.fixedDeltaTime, settings.range - flown);
        if (step <= 0f) { ServerReturn(); return; }

        if (!TryHit(step, out RaycastHit hit))
        {
            transform.position += direction * step;
            flown += step;
            return;
        }

        // Unity gives no hit point for something it was already touching
        Vector3 point = hit.distance > 0f ? hit.point : transform.position;
        surface = hit.distance > 0f ? hit.normal : -direction;
        transform.position = point;

        // Bounces off shields
        if (hit.collider.GetComponentInParent<PlacedShield>() != null) { ServerReturn(); return; }
        if (hit.collider.TryGetComponent(out PlayerShield shield) && shield.ServerAbsorb(point - direction * 3f, settings.shieldDamage)) { ServerReturn(); return; }

        target = hit.collider.GetComponentInParent<Movement>();
        if (target != null)
        {
            targetHealth = target.GetComponent<Health>();
            hookedOffset.Value = Vector3.ProjectOnPlane(-direction, Vector3.up).normalized * 0.35f;
            hookedPlayer.Value = target.GetComponent<NetworkObject>();
            owner.BroadcastEvent(PlayerEvent.Hit, point);   // hit marker
        }
        Enter(Phase.Hooked);
    }

    // Nearest wall or player. Flies past its owner, projectiles and things players have placed, except shields.
    private bool TryHit(float distance, out RaycastHit nearest)
    {
        nearest = default;
        bool found = false;
        int count = Physics.SphereCastNonAlloc(transform.position, settings.radius * size.Shown, direction, hits, distance, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            if (found && hits[i].distance >= nearest.distance) continue;
            var thing = hits[i].collider.GetComponentInParent<NetworkObject>();
            if (thing != null && (thing == owner.NetworkObject || (!thing.TryGetComponent(out Movement _) && !thing.TryGetComponent(out PlacedShield _)))) continue;
            nearest = hits[i];
            found = true;
        }
        return found;
    }

    private void PullSelf()
    {
        Vector3 to = PullSelfTo();
        float left = Vector3.Distance(owner.transform.position, to);
        if (left < 0.4f || (target != null && PlayersApart() <= settings.playerGap))
        {
            ownerMovement.ServerStopPull(this);
            ownerMovement.ServerLaunch(target == null && Mathf.Abs(surface.y) < 0.5f ? -surface * 2f + Vector3.up * settings.wallHop : Vector3.zero);
            ServerReturn();
        }
        else if (IsBlocked(left) || !ownerMovement.ServerPull(this, to, settings.pullSelfSpeed)) ServerReturn();
    }

    private void PullTarget()
    {
        if (PlayersApart() <= settings.playerGap)
        {
            target.ServerStopPull(this);
            target.ServerLaunch(Vector3.zero);
            ServerReturn();
        }
        else if (IsBlocked(PlayersApart()) || !target.ServerPull(this, PullTargetTo(), settings.pullEnemySpeed)) ServerReturn();
    }

    // No longer getting closer, e.g. there's a wall in the way
    private bool IsBlocked(float distance)
    {
        if (distance < closest - 0.05f) { closest = distance; blockedTime = 0f; }
        else blockedTime += Time.fixedDeltaTime;
        return blockedTime > BlockedTime || phaseTime > MaxPullTime;
    }

    private float PlayersApart() => Vector3.Distance(owner.transform.position, target.transform.position);

    // Where the middle of the player ends up: against the wall, or on or under a floor
    private Vector3 PullSelfTo()
    {
        if (target != null) return target.transform.position;
        return transform.position + surface * (Mathf.Lerp(0.6f, 1.1f, Mathf.Abs(surface.y)) * owner.transform.lossyScale.y);
    }

    private Vector3 PullTargetTo() => owner.transform.position;

    // Jump out of the pull early
    private void OnOwnerInput(InputPayload input)
    {
        if (phase != Phase.PullingSelf) return;
        bool jump = input.buttons.Has(Buttons.Jump);
        if (jump && jumpReleased)
        {
            Vector3 velocity = ownerMovement.HorizontalVelocity + Vector3.up * Mathf.Max(0f, ownerMovement.VerticalVelocity);
            ownerMovement.ServerStopPull(this);
            ownerMovement.ServerLaunch(velocity * 0.7f + Vector3.up * settings.jumpBoost);
            ServerReturn();
        }
        jumpReleased |= !jump;
    }

    private void Enter(Phase next)
    {
        phase = next;
        phaseTime = blockedTime = 0f;
        closest = float.MaxValue;
    }

    private void ServerReturn()
    {
        LetGo();
        if (target != null) transform.position = target.transform.position;
        target = null;
        targetHealth = null;
        hookedPlayer.Value = default;
        Enter(Phase.Returning);
    }

    private void LetGo()
    {
        if (ownerMovement != null) ownerMovement.ServerStopPull(this);
        if (target != null) target.ServerStopPull(this);
    }

    private void FlyBack()
    {
        Vector3 to = owner.transform.position - transform.position;
        float step = settings.returnSpeed * Time.fixedDeltaTime;
        if (to.magnitude <= step + 0.5f || phaseTime > 2f) { NetworkObject.Despawn(); return; }
        transform.position += to.normalized * step;
        transform.rotation = Quaternion.LookRotation(-to);
    }

    // ---------------- Every client ----------------

    private PowerBeams thrower;
    private int Hand => ownerSlot.Value / 2;

    public override void OnNetworkSpawn()
    {
        foreach (NetworkObject obj in NetworkManager.SpawnManager.SpawnedObjectsList)
            if (obj.IsPlayerObject && obj.OwnerClientId == OwnerClientId) thrower = obj.GetComponent<PowerBeams>();
        if (thrower != null && thrower.TryGetComponent(out PlayerHeldItems items)) items.SetAway(Hand, true);
        DrawRope();
    }

    public override void OnNetworkDespawn()
    {
        if (thrower != null && thrower.TryGetComponent(out PlayerHeldItems items)) items.SetAway(Hand, false);
        if (!IsServer || owner == null) return;

        LetGo();
        owner.ServerInputProcessed -= OnOwnerInput;
        owner.Hook = null;
        if (owner.IsSpawned) owner.GetComponent<PowerController>().ServerStartCooldown(ownerSlot.Value);   // not when the match ends or they leave
    }

    private void LateUpdate()
    {
        // Follow the player it's in exactly, instead of trailing behind over the network
        if (hookedPlayer.Value.TryGet(out NetworkObject player)) model.position = player.transform.position + hookedOffset.Value;
        else model.localPosition = Vector3.zero;
        DrawRope();
    }

    private void DrawRope()
    {
        rope.enabled = thrower != null;
        if (thrower == null) return;
        rope.widthMultiplier = ropeWidth * size.Shown;
        rope.SetPosition(0, thrower.HandPosition(Hand));
        rope.SetPosition(1, ropeEnd.position);
    }
}
