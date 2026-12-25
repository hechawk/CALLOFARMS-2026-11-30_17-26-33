using UnityEngine;
using UnityEngine.Rendering;

// Being a missile: the server runs the rules, every client shows it, and the owner gets a third person camera looking down.
[DefaultExecutionOrder(901)]   // after PlayerBurrow, before the death camera
public class PlayerMissile : MonoBehaviour
{
    [Tooltip("The missile and its smoke. The model points up.")]
    [SerializeField] private Transform visual;
    [SerializeField] private GameObject model;
    [SerializeField] private ParticleSystem trail;
    [Tooltip("Shown on the ground where it's going to land")]
    [SerializeField] private GameObject markerPrefab;

    [Header("Camera")]
    [SerializeField] private Camera cam;
    [SerializeField] private float cameraDistance = 8f;
    [SerializeField] private float cameraTime = 0.25f;
    [Tooltip("Added to where the player looks, so the ground is in view")]
    [SerializeField] private float lookDown = 50f;
    [SerializeField] private float minPitch = 25f, maxPitch = 85f;

    private const float MaxTime = 8f;

    private PlayerNetwork net;
    private PlayerLook look;
    private Movement movement;
    private Health health;
    private PowerController powers;
    private CharacterController controller;

    // Server only
    private MissileEffect settings;
    private int slot;
    private float launchHeight, time;
    private bool flying;

    // Every client
    private bool shown;
    private float pulledBack;    // camera: 0 = first person, 1 = third
    private Transform marker;

    private int Scenery => ~((1 << gameObject.layer) | (1 << 2));

    private MissilePhase Phase
    {
        get
        {
            if (net.IsOwner || net.IsServer) return movement.Missile;
            if ((net.Pose.Value & PoseFlags.MissileUp) != 0) return MissilePhase.Rising;
            return (net.Pose.Value & PoseFlags.MissileDown) != 0 ? MissilePhase.Falling : MissilePhase.None;
        }
    }

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        look = GetComponent<PlayerLook>();
        movement = GetComponent<Movement>();
        health = GetComponent<Health>();
        powers = GetComponent<PowerController>();
        controller = GetComponent<CharacterController>();
        model.SetActive(false);
        net.ServerInputProcessed += OnServerInput;
    }

    private void OnDestroy()
    {
        net.ServerInputProcessed -= OnServerInput;
        if (marker != null) Destroy(marker.gameObject);
    }

    // ---------------- Server: the rules ----------------

    // False with something too close above
    public bool ServerStart(MissileEffect effect, int powerSlot)
    {
        if (movement.Transformed || health.IsDead) return false;
        float radius = controller.radius * transform.lossyScale.x * 0.9f;
        if (Physics.SphereCast(transform.position, radius, Vector3.up, out _, effect.minHeight, Scenery, QueryTriggerInteraction.Ignore)) return false;

        settings = effect;
        slot = powerSlot;
        launchHeight = transform.position.y;
        time = 0f;
        flying = true;
        movement.ServerSetMissile(MissilePhase.Rising);
        return true;
    }

    private void OnServerInput(InputPayload input)
    {
        if (!flying || movement.Stopped) return;
        time += Time.fixedDeltaTime;

        if (health.IsDead) ServerEnd(false);
        else if (movement.Missile == MissilePhase.Rising)
        {
            if (movement.MissileStopped || transform.position.y >= launchHeight + settings.height) movement.ServerSetMissile(MissilePhase.Falling);
        }
        else if (movement.MissileStopped || time > MaxTime) ServerEnd(true);
    }

    private void ServerEnd(bool landed)
    {
        flying = false;
        movement.ServerSetMissile(MissilePhase.None);
        powers.ServerStartCooldown(slot);
        if (!landed) return;

        Vector3 feet = transform.position + Vector3.up * ((controller.center.y - controller.height * 0.5f) * transform.lossyScale.y + 0.2f);
        var ctx = new PowerContext { net = net, ownerClientId = net.OwnerClientId, origin = feet, point = feet, from = feet, normal = Vector3.up, aim = Vector3.down };
        ctx.size = ctx.UserSize;
        foreach (PowerEffect effect in settings.onLand) effect.ServerApply(ctx);
        movement.ServerLaunch(Vector3.up * settings.hop);
    }

    // ---------------- Every client: looks ----------------

    private void LateUpdate()
    {
        if (!net.IsSpawned) return;
        MissilePhase phase = Phase;
        bool flyingNow = phase != MissilePhase.None;
        if (flyingNow != shown) Show(flyingNow);

        if (flyingNow)
        {
            Quaternion pointing = Quaternion.Euler(phase == MissilePhase.Falling ? 180f : 0f, 0f, 0f);
            visual.localRotation = Quaternion.RotateTowards(visual.localRotation, pointing, 720f * Time.deltaTime);
        }
        ShowMarker(phase == MissilePhase.Falling);
        if (net.IsOwner) MoveCamera(flyingNow);
    }

    private void Show(bool missile)
    {
        shown = missile;
        visual.localRotation = Quaternion.identity;
        model.SetActive(missile);

        // Not with the renderers' own on/off switches, which the death effects use
        foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
        {
            // PlayerAnimator hides everything on the owner's own body, but they do need to see the missile
            if (r.transform.IsChildOf(visual)) r.shadowCastingMode = ShadowCastingMode.On;
            else r.forceRenderingOff = missile;
        }

        if (missile) trail.Play();
        else trail.Stop(true, ParticleSystemStopBehavior.StopEmitting);
    }

    private void ShowMarker(bool show)
    {
        RaycastHit ground = default;
        show = show && Physics.Raycast(transform.position, Vector3.down, out ground, 200f, Scenery, QueryTriggerInteraction.Ignore);
        if (show && marker == null) marker = Instantiate(markerPrefab).transform;
        if (marker == null) return;

        marker.gameObject.SetActive(show);
        if (show) marker.SetPositionAndRotation(ground.point, Quaternion.FromToRotation(Vector3.up, ground.normal));
    }

    private void MoveCamera(bool missile)
    {
        if (!missile && pulledBack <= 0f) return;
        pulledBack = Mathf.MoveTowards(pulledBack, missile ? 1f : 0f, Time.deltaTime / Mathf.Max(0.01f, cameraTime));

        Transform view = cam.transform, firstPerson = view.parent;
        if (pulledBack <= 0f || health.IsDead)
        {
            pulledBack = 0f;
            view.localPosition = Vector3.zero;
            view.localRotation = Quaternion.identity;
            return;
        }

        Quaternion rotation = Quaternion.Euler(Mathf.Clamp(look.Pitch + lookDown, minPitch, maxPitch), look.Yaw, 0f);
        float distance = PlayerBurrow.ClearDistance(transform.position, rotation, cameraDistance, Scenery);
        PlayerBurrow.PlaceCamera(view, firstPerson, transform.position, rotation, distance, pulledBack);
    }
}
