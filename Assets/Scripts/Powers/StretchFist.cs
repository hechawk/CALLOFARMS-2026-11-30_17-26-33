using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// The hand of a Stretchy Arm while it's out, and the arm behind it. The server flies it; every client draws the arm along the way it went.
// Shooting any part of it makes it snap back.
[DefaultExecutionOrder(1000)]   // after the camera and animations have moved the hand
public class StretchFist : NetworkBehaviour, IDamageable
{
    private enum Phase { Flying, Returning, Holding }

    [SerializeField] private Transform model;
    [SerializeField] private GameObject closedHand, openHand;
    [SerializeField] private SphereCollider solid;
    [SerializeField] private MeshFilter arm;       // its mesh is made here
    [SerializeField] private float armRadius = 0.05f;

    private readonly NetworkVariable<byte> ownerHand = new();
    private readonly NetworkVariable<bool> grabbing = new();
    private readonly NetworkVariable<bool> comingBack = new();
    private readonly NetworkVariable<bool> goesFar = new();

    private SizeModifiable size;
    private Tempo tempo;

    private const float PathStep = 0.35f;           // metres between the points of the path
    private const int PointsPerCollider = 3;

    private void Awake()
    {
        size = GetComponent<SizeModifiable>();
        tempo = GetComponent<Tempo>();
    }

    // The player's own shots go past their own arm
    public static bool IsOwn(Collider collider, PlayerNetwork player)
    {
        if (player == null || (player.Fists[0] == null && player.Fists[1] == null)) return false;
        var fist = collider.GetComponentInParent<StretchFist>();
        return fist != null && fist.owner == player;
    }

    // ---------------- Server ----------------

    private StretchArmEffect settings;
    private PlayerNetwork owner;
    private Movement ownerMovement;
    private Health ownerHealth;
    private Transform ownerEye;
    private Phase phase;
    private int slot;
    private float charge, range, flown, phaseTime, damageTaken;
    private Vector3 direction, launchedFrom, aim;
    private Vector2 heading, launchedTo;            // pitch and yaw, for steering
    private Vector2? steerStart;                    // where the mouse was when it took over
    private Vector3 lastPosition;                   // before the last physics step
    private Quaternion lastRotation;
    private Vector2 turned;                         // how far the mouse has turned it since
    private Buttons before;
    private readonly List<Vector3> path = new();    // where it has been, from the hand on
    private readonly List<CapsuleCollider> solids = new();
    private Movement held;
    private Health heldHealth;

    private static readonly RaycastHit[] hits = new RaycastHit[24];

    public void ServerLaunch(StretchArmEffect effect, PowerContext ctx)
    {
        settings = effect;
        owner = ctx.net;
        ownerMovement = owner.GetComponent<Movement>();
        ownerHealth = owner.GetComponent<Health>();
        slot = ctx.slot;
        charge = ctx.charge;
        aim = direction = ctx.aim.normalized;
        launchedFrom = ctx.origin;
        heading = launchedTo = new Vector2(-Mathf.Asin(aim.y), Mathf.Atan2(aim.x, aim.z)) * Mathf.Rad2Deg;
        before = Buttons.LeftClick | Buttons.RightClick;   // has to be let go first
        range = Mathf.Lerp(settings.shortRange, settings.range, charge) * Mathf.Lerp(1f, ctx.UserSize, 0.5f);

        ownerHand.Value = (byte)ctx.hand;
        grabbing.Value = settings.grab;
        goesFar.Value = charge >= settings.followCharge;
        size.ServerStartAt(ctx.UserSize);
        path.Add(transform.position);
        lastPosition = transform.position;
        lastRotation = transform.rotation;
        owner.Fists[ctx.hand] = this;
        owner.ServerInputProcessed += OnOwnerInput;
        NetworkObject.SpawnWithOwnership(ctx.ownerClientId);   // so it goes away if the player leaves
    }

    private void OnOwnerInput(InputPayload input)
    {
        aim = Quaternion.Euler(Mathf.Clamp(input.pitch, -85f, 85f), input.yaw, 0f) * Vector3.forward;
        if (input.steering)
        {
            steerStart ??= input.steer;
            turned = input.steer - steerStart.Value;
        }

        Buttons clicks = input.buttons & (Buttons.LeftClick | Buttons.RightClick);
        bool rightHand = input.buttons.Has(Buttons.RightHandActive);
        bool clicked = (clicks & ~before) != 0 && rightHand == (ownerHand.Value == 1);
        before = clicks;
        if (!clicked || tempo.Stopped || ownerMovement.Stopped) return;

        if (phase == Phase.Holding) Throw();
        else if (phase == Phase.Flying) ComeBack();
    }

    public bool ServerTakeDamage(in DamageInfo info)
    {
        if (!IsServer || !IsSpawned || info.amount <= 0 || info.attackerClientId == OwnerClientId || PlayerTeam.IsFriendly(info.attackerClientId, owner) || (phase == Phase.Returning && held == null)) return false;
        damageTaken += info.amount;
        if (damageTaken >= settings.health * size.Current.Value) { LetGo(); ComeBack(); }
        return true;
    }

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned) return;
        lastPosition = transform.position;
        lastRotation = transform.rotation;
        if (owner == null || !owner.IsSpawned || ownerHealth.IsDead) { NetworkObject.Despawn(); return; }
        if (tempo.Stopped || ownerMovement.Stopped) return;

        float step = Time.fixedDeltaTime * tempo.Pace;
        phaseTime += step;
        if (!ownerMovement.CanAct) { LetGo(); ComeBack(); }

        // Someone who dies, leaves, goes underground or turns into a missile slips out of the hand
        if (heldHealth is not null && (heldHealth == null || heldHealth.IsDead || held.Transformed || held.Waiting)) LetGo();

        if (phase == Phase.Flying) Fly(step);
        else if (phase == Phase.Holding) Hold();
        else FlyBack(step);
        if (IsSpawned) PlaceSolids();
    }

    private void Fly(float step)
    {
        if (settings.steering > 0f)
        {
            float turn = settings.steering * step;
            if (turned.sqrMagnitude < 0.1f && heading == launchedTo)
            {
                // Not steered yet: it starts beside the head, so bring it to where the crosshair was
                Vector3 forward = Quaternion.Euler(launchedTo.x, launchedTo.y, 0f) * Vector3.forward;
                Vector3 ahead = launchedFrom + forward * (Vector3.Distance(launchedFrom, transform.position) + 2f * size.Current.Value);
                direction = Vector3.RotateTowards(direction, (ahead - transform.position).normalized, turn * Mathf.Deg2Rad, 0f).normalized;
            }
            else
            {
                Vector2 target = launchedTo + turned;
                target.x = Mathf.Clamp(target.x, -85f, 85f);
                heading = Vector2.MoveTowards(heading, target, turn);
                direction = Quaternion.Euler(heading.x, heading.y, 0f) * Vector3.forward;
            }
        }

        float distance = Mathf.Min(settings.speed * step, range - flown);
        if (distance <= 0f) { ComeBack(); return; }

        transform.rotation = Quaternion.LookRotation(direction);
        if (!TryHit(distance, out RaycastHit hit))
        {
            transform.position += direction * distance;
            flown += distance;
            if (Vector3.Distance(path[^1], transform.position) >= PathStep) path.Add(transform.position);
            return;
        }

        transform.position += direction * hit.distance;
        if (settings.grab) Grab(hit);
        else Punch(hit);
    }

    // Nearest wall or something it can hit. Flies past its owner and everything of theirs, and past thrown things.
    private bool TryHit(float distance, out RaycastHit nearest)
    {
        nearest = default;
        bool found = false;
        int count = Physics.SphereCastNonAlloc(transform.position, settings.radius * size.Shown, direction, hits, distance, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = hits[i];
            if (found && hit.distance >= nearest.distance) continue;
            var thing = hit.collider.GetComponentInParent<NetworkObject>();
            if (thing != null && !Building.IsScenery(hit.collider))
            {
                if (thing == NetworkObject || thing == owner.NetworkObject || hit.collider.GetComponentInParent<Projectile>() != null) continue;
                bool isPlayer = thing.IsPlayerObject || thing.TryGetComponent(out Movement _);
                bool isShield = thing.TryGetComponent(out PlacedShield _);
                if (!isPlayer && !isShield && (settings.grab || thing.OwnerClientId == OwnerClientId || !thing.TryGetComponent(out IDamageable _))) continue;
                if (thing.TryGetComponent(out BubbleDome dome) && !dome.Blocks(transform.position, direction)) continue;
            }
            nearest = hit;
            found = true;
        }
        return found;
    }

    private void Punch(RaycastHit hit)
    {
        // Unity gives no hit point for something it was already touching
        Vector3 point = hit.distance > 0f ? hit.point : transform.position;
        if (hit.collider.GetComponentInParent<IDamageable>() is Component victim)
        {
            Vector3 from = point - direction * 3f;
            bool shielded = victim.TryGetComponent(out PlayerShield shield) && shield.ServerCovers(from);
            bool hurt = ((IDamageable)victim).ServerTakeDamage(new DamageInfo
            {
                amount = Mathf.Max(1, Mathf.RoundToInt(Mathf.Lerp(settings.weakDamage, settings.fullDamage, charge) * size.Current.Value)),
                attackerClientId = OwnerClientId,
                hitPoint = point,
                from = from
            });
            if (hurt) owner.BroadcastEvent(PlayerEvent.Hit, point);
            if (hurt && !shielded && victim.TryGetComponent(out Movement movement) && !movement.Transformed)
            {
                float knock = Mathf.Lerp(settings.weakKnock, settings.fullKnock, charge) * Mathf.Sqrt(size.Current.Value);
                movement.ServerLaunch(Vector3.ProjectOnPlane(direction, Vector3.up) * knock + Vector3.up * (knock * 0.35f + Mathf.Max(0f, direction.y) * knock));
            }
        }
        ComeBack();
    }

    private void Grab(RaycastHit hit)
    {
        Vector3 from = transform.position - direction * 3f;
        var player = hit.collider.GetComponentInParent<Movement>();
        if (player != null && !player.Transformed && !(player.TryGetComponent(out PlayerShield shield) && shield.ServerAbsorb(from, settings.shieldDamage)))
        {
            held = player;
            heldHealth = player.GetComponent<Health>();
            owner.BroadcastEvent(PlayerEvent.Hit, transform.position);   // hit marker
        }
        ComeBack();
    }

    private void Hold()
    {
        if (held == null || phaseTime > settings.holdTime) { LetGo(); ComeBack(); return; }
        Vector3 spot = HoldSpot();
        float speed = Mathf.Min(settings.dragSpeed, Vector3.Distance(held.transform.position, spot) * 8f);   // slows down on arrival
        if (!held.ServerPull(this, spot, speed) || IsTooFar()) { LetGo(); ComeBack(); return; }
        FollowHeld();
    }

    // Not down into the floor or far overhead
    private Vector3 HoldSpot()
    {
        Vector3 forward = Quaternion.Euler(Mathf.Clamp(Mathf.Asin(-aim.y) * Mathf.Rad2Deg, -50f, 0f), Mathf.Atan2(aim.x, aim.z) * Mathf.Rad2Deg, 0f) * Vector3.forward;
        return owner.transform.position + forward * (settings.holdDistance * 0.5f * (owner.transform.lossyScale.x + held.transform.lossyScale.x));
    }

    private void Throw()
    {
        Movement thrown = held;
        LetGo();
        if (thrown != null) thrown.ServerLaunch(aim * settings.throwSpeed + Vector3.up * 3f);
        ComeBack();
    }

    private void FollowHeld()
    {
        Vector3 towardsOwner = Vector3.ProjectOnPlane(owner.transform.position - held.transform.position, Vector3.up).normalized;
        transform.position = held.transform.position + (towardsOwner * 0.4f + Vector3.up * 0.25f) * held.transform.lossyScale.x;
        if (towardsOwner != Vector3.zero) transform.rotation = Quaternion.LookRotation(-towardsOwner);
    }

    private bool IsTooFar() => Vector3.Distance(held.transform.position, owner.transform.position) > settings.range * 1.5f;

    private void ComeBack()
    {
        if (phase == Phase.Returning) return;
        phase = Phase.Returning;
        phaseTime = 0f;
        comingBack.Value = true;
    }

    private void LetGo()
    {
        if (held != null)
        {
            held.ServerStopPull(this);
            held.ServerLaunch(Vector3.zero);   // stops there, instead of flying on into the owner
        }
        held = null;
        heldHealth = null;
    }

    // The same way it came
    private void FlyBack(float step)
    {
        if (held != null) { Drag(); return; }
        if (phaseTime > 3f) { NetworkObject.Despawn(); return; }

        float left = settings.returnSpeed * step;
        while (left > 0f)
        {
            Vector3 to = path.Count > 0 ? path[^1] : HandSpot;
            float distance = Vector3.Distance(transform.position, to);
            if (distance > left)
            {
                transform.position = Vector3.MoveTowards(transform.position, to, left);
                transform.rotation = Quaternion.LookRotation(transform.position - to);
                return;
            }
            transform.position = to;
            left -= distance;
            if (path.Count == 0) { NetworkObject.Despawn(); return; }
            path.RemoveAt(path.Count - 1);
        }
    }

    // Someone in the hand comes straight to the owner
    private void Drag()
    {
        path.Clear();
        Vector3 spot = HoldSpot();
        if (phaseTime > 2.5f || IsTooFar() || !held.ServerPull(this, spot, Mathf.Clamp(Vector3.Distance(held.transform.position, spot) * 8f, 2f, settings.dragSpeed * tempo.Pace))) { LetGo(); return; }
        FollowHeld();
        if (Vector3.Distance(held.transform.position, spot) > 0.5f) return;
        phase = Phase.Holding;
        phaseTime = 0f;
    }

    private Vector3 HandSpot => owner.transform.position + (owner.transform.right * (ownerHand.Value == 0 ? -0.3f : 0.3f) + Vector3.up * 0.4f) * owner.transform.lossyScale.x;

    // Capsules along the arm for others to hit. Not right next to the owner, where they'd protect them.
    private void PlaceSolids()
    {
        solid.radius = settings.radius * size.Shown;
        int used = 0;
        Vector3 from = HandSpot;
        for (int i = PointsPerCollider - 1; ; i += PointsPerCollider)
        {
            bool last = i >= path.Count;
            Vector3 to = last ? transform.position : path[i];
            Vector3 way = to - from;
            if (way.magnitude > 0.05f)
            {
                if (used == solids.Count) solids.Add(NewSolid());
                CapsuleCollider part = solids[used++];
                part.transform.SetPositionAndRotation((from + to) / 2f, Quaternion.LookRotation(way));
                part.radius = armRadius * 1.6f * size.Shown;
                part.height = way.magnitude;
                part.enabled = Vector3.Distance(owner.transform.position, part.transform.position) > 1.3f * owner.transform.lossyScale.x;
            }
            from = to;
            if (last) break;
        }
        for (int i = used; i < solids.Count; i++) solids[i].enabled = false;
    }

    private CapsuleCollider NewSolid()
    {
        var part = new GameObject("Arm Part") { layer = solid.gameObject.layer }.AddComponent<CapsuleCollider>();
        part.transform.SetParent(transform, false);
        part.direction = 2;   // along Z
        part.excludeLayers = solid.excludeLayers;
        return part;
    }

    // ---------------- Every client ----------------

    private PowerBeams thrower;
    private PlayerLook steeredWith;    // only for the player it belongs to, on their computer
    private readonly List<Vector3> trail = new();
    private Mesh mesh;
    private readonly List<Vector3> vertices = new(), normals = new();
    private readonly List<int> triangles = new();
    private const int Sides = 10;

    public override void OnNetworkSpawn()
    {
        foreach (NetworkObject obj in NetworkManager.SpawnManager.SpawnedObjectsList)
            if (obj.IsPlayerObject && obj.OwnerClientId == OwnerClientId) thrower = obj.GetComponent<PowerBeams>();
        if (owner != null) thrower = owner.GetComponent<PowerBeams>();
        SetHandGone(true);
        if (thrower != null && !grabbing.Value && thrower.GetComponent<PlayerNetwork>().IsOwner)
        {
            steeredWith = thrower.GetComponent<PlayerLook>();
            steeredWith.StartSteering(this);
        }

        closedHand.SetActive(!grabbing.Value);
        openHand.SetActive(grabbing.Value);
        if (ownerHand.Value == 1) model.GetChild(0).localScale = new Vector3(-1f, 1f, 1f);   // it's a left hand
        arm.sharedMesh = mesh = new Mesh();
        mesh.MarkDynamic();
        DrawArm();
    }

    public override void OnNetworkDespawn()
    {
        SetHandGone(false);
        StopSteering();
        Destroy(mesh);
        if (!IsServer || owner == null) return;

        LetGo();
        owner.ServerInputProcessed -= OnOwnerInput;
        owner.Fists[ownerHand.Value] = null;
        if (owner.IsSpawned) owner.GetComponent<PowerController>().ServerStartCooldown(slot);   // not when the match ends or they leave
    }

    // Gives the mouse back to the camera
    private void StopSteering()
    {
        if (steeredWith != null) steeredWith.StopSteering(this);
        steeredWith = null;
    }

    private void SetHandGone(bool gone)
    {
        if (thrower == null) return;
        thrower.SetHandGone(ownerHand.Value, gone);
        if (thrower.TryGetComponent(out PlayerHeldItems items)) items.SetAway(ownerHand.Value, gone);   // keeps the arm raised
    }

    private void LateUpdate()
    {
        if (comingBack.Value) StopSteering();
        if (!IsSpawned) return;
        if (IsServer) model.SetPositionAndRotation(ShownPosition, Quaternion.Slerp(lastRotation, transform.rotation, StepProgress));
        if (thrower != null) DrawArm();
    }

    // The server moves it in physics steps, which looks jerky up close, so there it's shown gliding from one to the next.
    // Other players already get that from the NetworkTransform.
    public Vector3 ShownPosition => IsServer ? Vector3.Lerp(lastPosition, transform.position, StepProgress) : transform.position;
    public float Size => size.Shown;
    public bool CameraFollows => goesFar.Value;
    private static float StepProgress => Mathf.Clamp01((Time.time - Time.fixedTime) / Time.fixedDeltaTime);

    // Server: the mouse can only steer one hand at a time
    public bool IsSteered => !settings.grab && phase == Phase.Flying;

    private void DrawArm()
    {
        if (thrower == null) return;
        Vector3 hand = thrower.SleevePosition(ownerHand.Value), fist = ShownPosition;

        // On the way back it takes the bends out again as it passes them
        if (!comingBack.Value)
        {
            if (Vector3.Distance(trail.Count > 0 ? trail[^1] : hand, fist) >= PathStep) trail.Add(fist);
        }
        else
            while (trail.Count > 0)
            {
                Vector3 last = trail[^1], previous = trail.Count > 1 ? trail[^2] : hand;
                bool passed = Vector3.Dot(fist - last, previous - last) > 0f || Vector3.Distance(fist, last) < 0.1f;
                if (!passed && Vector3.Distance(fist, last) < 3f) break;
                trail.RemoveAt(trail.Count - 1);
            }

        vertices.Clear();
        normals.Clear();
        triangles.Clear();
        float full = armRadius * size.Shown;
        Vector3 wrist = fist - model.forward * (0.18f * size.Shown);
        Vector3 at = hand, up = Vector3.up;
        for (int i = 0; i <= trail.Count + 1; i++)
        {
            Vector3 point = i == 0 ? hand : i <= trail.Count ? trail[i - 1] : wrist;
            Vector3 next = i == trail.Count + 1 ? fist : i == trail.Count ? wrist : trail[i];
            Vector3 along = (next - at).normalized;
            if (along == Vector3.zero) along = model.forward;
            at = point;

            // Thin where it leaves the sleeve, so it doesn't fill the owner's view
            float width = full * Mathf.Lerp(0.55f, 1f, Vector3.Distance(point, hand) / 1.5f);
            Vector3 side = Vector3.Cross(up, along);
            if (side.sqrMagnitude < 0.01f) side = Vector3.Cross(Vector3.right, along);
            side.Normalize();
            up = Vector3.Cross(along, side);
            AddRing(point, side, up, width);
        }

        arm.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        mesh.Clear();
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
    }

    private void AddRing(Vector3 centre, Vector3 side, Vector3 up, float width)
    {
        int first = vertices.Count;
        for (int s = 0; s < Sides; s++)
        {
            float angle = s * Mathf.PI * 2f / Sides;
            Vector3 way = side * Mathf.Cos(angle) + up * Mathf.Sin(angle);
            vertices.Add(centre + way * width);
            normals.Add(way);
        }
        if (first == 0) return;
        for (int s = 0; s < Sides; s++)
        {
            int a = first + s, b = first + (s + 1) % Sides;
            triangles.AddRange(new[] { a, a - Sides, b - Sides, a, b - Sides, b });
        }
    }
}
