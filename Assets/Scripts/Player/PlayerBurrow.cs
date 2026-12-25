using UnityEngine;
using UnityEngine.Rendering;

// Being underground: the server runs the rules, every client shows the dirt, and the owner gets a third person camera.
[DefaultExecutionOrder(900)]   // after the camera effects, before the death camera
public class PlayerBurrow : MonoBehaviour
{
    [Header("Body")]
    [SerializeField] private Transform body;
    [SerializeField] private float sinkDepth = 2f;
    [SerializeField] private float sinkTime = 0.15f;

    [Header("Dirt, at the player's feet")]
    [SerializeField] private Transform dirt;
    [SerializeField] private GameObject mound;
    [Tooltip("Shows the mound through walls, only to the player who is underground")]
    [SerializeField] private Material behindWalls;
    [Tooltip("Run while underground")]
    [SerializeField] private ParticleSystem[] moving;
    [Tooltip("Plays going in and coming out")]
    [SerializeField] private ParticleSystem burst;

    [Header("Camera")]
    [SerializeField] private Camera cam;
    [SerializeField] private float cameraDistance = 5f;
    [SerializeField] private float cameraHeight = 0.6f;
    [SerializeField] private float cameraTime = 0.2f;
    [SerializeField] private float minPitch = 8f, maxPitch = 80f;

    private const float NoGroundTime = 0.2f;
    private const float MaxExitDistance = 8f;
    private const float CameraRadius = 0.25f;
    private static readonly Collider[] overlaps = new Collider[16];

    private PlayerNetwork net;
    private PlayerLook look;
    private Movement movement;
    private Health health;
    private PowerController powers;
    private CharacterController own;

    // Server only
    private BurrowEffect settings;
    private int slot;
    private float timeUnder, timeOffGround;
    private Vector3 startedAt;

    // Every client
    private bool shown;
    private float sunk;          // 0 = standing, 1 = out of sight
    private bool bodyHidden;
    private Vector3 bodyHome;
    private float pulledBack;    // camera: 0 = first person, 1 = third
    private float viewDistance;
    private Renderer[] outline;

    private int Scenery => ~((1 << gameObject.layer) | (1 << 2));

    private bool IsUnder => net.IsOwner || net.IsServer ? movement.Burrowed : (net.Pose.Value & PoseFlags.Burrowed) != 0;

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        look = GetComponent<PlayerLook>();
        movement = GetComponent<Movement>();
        health = GetComponent<Health>();
        powers = GetComponent<PowerController>();
        own = GetComponent<CharacterController>();
        bodyHome = body.localPosition;
        mound.SetActive(false);
        net.ServerInputProcessed += OnServerInput;
    }

    private void OnDestroy() => net.ServerInputProcessed -= OnServerInput;

    // ---------------- Server: the rules ----------------

    // False if they aren't standing on something, or are hanging over its edge
    public bool ServerStart(BurrowEffect effect, int powerSlot)
    {
        if (!movement.Grounded || movement.Transformed || !movement.IsOverGround) return false;
        settings = effect;
        slot = powerSlot;
        timeUnder = timeOffGround = 0f;
        startedAt = transform.position;
        health.ServerProtected = true;
        movement.ServerSetBurrowed(true);
        return true;
    }

    private void OnServerInput(InputPayload input)
    {
        if (!movement.Burrowed || movement.Stopped) return;

        timeUnder += Time.fixedDeltaTime;
        timeOffGround = movement.Grounded ? 0f : timeOffGround + Time.fixedDeltaTime;
        bool held = input.buttons.Has(slot % 2 == 0 ? Buttons.LeftClick : Buttons.RightClick);
        if (health.IsDead) ServerEnd(false);
        else if (!held || timeUnder >= settings.maxTime || timeOffGround > NoGroundTime || IsUnderSomeone()) ServerEnd(true);
    }

    // The dead and other burrowers don't have a collider to find
    private bool IsUnderSomeone()
    {
        int count = Physics.OverlapSphereNonAlloc(transform.position, 1f, overlaps, 1 << gameObject.layer, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            if (overlaps[i].transform == transform || !overlaps[i].TryGetComponent(out CharacterController other)) continue;

            // Closer than two players could stand, so starting right next to someone doesn't count
            float touching = own.radius * transform.lossyScale.x + other.radius * other.transform.lossyScale.x;
            Vector3 offset = other.transform.position - transform.position;
            if (new Vector2(offset.x, offset.z).magnitude < touching * 0.8f) return true;
        }
        return false;
    }

    private void ServerEnd(bool burstOut)
    {
        health.ServerProtected = false;
        if (burstOut) MoveToExit();
        movement.ServerSetBurrowed(false);
        powers.ServerStartCooldown(slot);
        if (!burstOut) return;

        foreach (Movement other in FindObjectsByType<Movement>())
            if (other != movement && !other.Transformed) Knock(other);
        movement.ServerLaunch(Vector3.up * settings.hop);
    }

    // Up right here if there's room, otherwise at the nearest free spot: never inside a wall
    private void MoveToExit()
    {
        Vector3 here = transform.position;
        if (movement.CanStandAt(here, out Vector3 exit))
        {
            if (Vector3.Distance(here, exit) > 0.02f) movement.ServerTeleport(exit);
            return;
        }

        for (float distance = 0.25f; distance <= MaxExitDistance; distance += 0.25f)
            for (int angle = 0; angle < 360; angle += 15)
                if (movement.CanStandAt(here + Quaternion.Euler(0f, angle, 0f) * Vector3.forward * distance, out exit))
                {
                    movement.ServerTeleport(exit);
                    return;
                }

        movement.ServerTeleport(startedAt);   // nowhere near, so back to where they went in
    }

    private void Knock(Movement other)
    {
        Vector3 away = other.transform.position - transform.position;
        if (away.magnitude > settings.knockRadius) return;
        if (Physics.Linecast(transform.position, other.transform.position, Scenery, QueryTriggerInteraction.Ignore)) return;   // behind a wall

        away.y = 0f;
        if (away.magnitude < 0.1f) away = transform.forward;   // right on top
        other.ServerLaunch(away.normalized * settings.knockBack + Vector3.up * settings.knockUp);
    }

    // ---------------- Every client: looks ----------------

    private void LateUpdate()
    {
        if (!net.IsSpawned) return;
        bool under = IsUnder;
        if (under != shown) ShowUnder(under);

        sunk = Mathf.MoveTowards(sunk, under ? 1f : 0f, Time.deltaTime / Mathf.Max(0.01f, sinkTime));
        body.localPosition = bodyHome + Vector3.down * (sinkDepth * sunk);
        bool hide = under && (net.IsOwner || sunk >= 1f);
        if (hide != bodyHidden) HideBody(hide);

        if (net.IsOwner) MoveCamera(under);
    }

    private void ShowUnder(bool under)
    {
        shown = under;
        if (under && net.IsOwner && outline == null) AddOutline();
        mound.SetActive(under);
        // PlayerAnimator hides everything on the owner's own body, but they do need to see the dirt
        foreach (Renderer r in dirt.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = ShadowCastingMode.On;
        foreach (ParticleSystem system in moving)
        {
            if (under) system.Play();
            else system.Stop(true, ParticleSystemStopBehavior.StopEmitting);   // the trail fades by itself
        }
        burst.Play();
    }

    private void AddOutline()
    {
        MeshFilter[] filters = mound.GetComponentsInChildren<MeshFilter>(true);
        outline = new Renderer[filters.Length];
        for (int i = 0; i < filters.Length; i++)
        {
            MeshFilter filter = filters[i];
            var copy = new GameObject("Behind Walls", typeof(MeshFilter), typeof(MeshRenderer));
            copy.transform.SetParent(filter.transform, false);
            copy.GetComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
            var materials = new Material[filter.sharedMesh.subMeshCount];
            System.Array.Fill(materials, behindWalls);
            outline[i] = copy.GetComponent<MeshRenderer>();
            outline[i].sharedMaterials = materials;
        }
    }

    // Separate from the renderers' own on/off switches, which the death effects use
    private void HideBody(bool hide)
    {
        bodyHidden = hide;
        foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
            if (!r.transform.IsChildOf(dirt)) r.forceRenderingOff = hide;
    }

    private void MoveCamera(bool under)
    {
        if (!under && pulledBack <= 0f) return;
        pulledBack = Mathf.MoveTowards(pulledBack, under ? 1f : 0f, Time.deltaTime / Mathf.Max(0.01f, cameraTime));

        Transform view = cam.transform, firstPerson = view.parent;
        if (pulledBack <= 0f || health.IsDead)
        {
            pulledBack = 0f;
            view.localPosition = Vector3.zero;
            view.localRotation = Quaternion.identity;
            return;
        }

        Quaternion rotation = Quaternion.Euler(Mathf.Clamp(look.Pitch + 15f, minPitch, maxPitch), look.Yaw, 0f);
        Vector3 focus = dirt.position + Vector3.up * cameraHeight;

        // Eased, because coming out from under a wall suddenly puts it right behind us
        float clear = ClearDistance(focus, rotation, cameraDistance, Scenery);
        viewDistance = pulledBack < 1f ? clear : Mathf.MoveTowards(viewDistance, clear, 25f * Time.deltaTime);
        PlaceCamera(view, firstPerson, focus, rotation, viewDistance, pulledBack);

        if (outline == null) return;
        bool hidden = Physics.Linecast(view.position, dirt.position + Vector3.up * 0.3f, Scenery, QueryTriggerInteraction.Ignore);
        foreach (Renderer r in outline) r.enabled = hidden;
    }

    // The camera helpers are also used by PlayerMissile

    // How far back the camera can go before a wall is in the way
    public static float ClearDistance(Vector3 focus, Quaternion rotation, float distance, int scenery) =>
        Physics.SphereCast(focus, CameraRadius, rotation * Vector3.back, out RaycastHit wall, distance, scenery, QueryTriggerInteraction.Ignore)
            ? wall.distance : distance;

    // Third person view. blend: 0 = first person, 1 = third.
    public static void PlaceCamera(Transform view, Transform firstPerson, Vector3 focus, Quaternion rotation, float distance, float blend)
    {
        Vector3 back = rotation * Vector3.back;
        float t = Mathf.SmoothStep(0f, 1f, blend);
        view.SetPositionAndRotation(
            Vector3.Lerp(firstPerson.position, focus + back * distance, t),
            Quaternion.Slerp(firstPerson.rotation, rotation, t));
    }
}
