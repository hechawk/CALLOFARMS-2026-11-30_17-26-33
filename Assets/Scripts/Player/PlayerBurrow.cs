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

    // Every client
    private bool shown;
    private float sunk;          // 0 = standing, 1 = out of sight
    private bool bodyHidden;
    private Vector3 bodyHome;
    private float pulledBack;    // camera: 0 = first person, 1 = third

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

    // False if they aren't standing on something
    public bool ServerStart(BurrowEffect effect, int powerSlot)
    {
        if (!movement.Grounded || movement.Burrowed) return false;
        settings = effect;
        slot = powerSlot;
        timeUnder = timeOffGround = 0f;
        health.ServerProtected = true;
        movement.ServerSetBurrowed(true);
        return true;
    }

    private void OnServerInput(InputPayload input)
    {
        if (!movement.Burrowed) return;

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
        movement.ServerSetBurrowed(false);
        powers.ServerStartCooldown(slot);
        if (!burstOut) return;

        foreach (Movement other in FindObjectsByType<Movement>())
            if (other != movement && !other.Burrowed) Knock(other);
        movement.ServerLaunch(Vector3.up * settings.hop);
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
        Vector3 back = rotation * Vector3.back;
        float distance = Physics.SphereCast(focus, CameraRadius, back, out RaycastHit wall, cameraDistance, Scenery, QueryTriggerInteraction.Ignore)
            ? wall.distance : cameraDistance;

        float t = Mathf.SmoothStep(0f, 1f, pulledBack);
        view.SetPositionAndRotation(
            Vector3.Lerp(firstPerson.position, focus + back * distance, t),
            Quaternion.Slerp(firstPerson.rotation, rotation, t));
    }
}
