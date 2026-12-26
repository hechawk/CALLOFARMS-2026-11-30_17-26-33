using Unity.Netcode;
using UnityEngine;

// The Bow and Arrow. The server decides how far the string is pulled; every client poses the arms to match,
// because there are no clips for it. Does nothing for players without a Draw Bow power.
[DefaultExecutionOrder(120)]   // after the animations and BodyArmAim, before anything that reads where the hands are
public class PlayerBow : NetworkBehaviour
{
    [SerializeField] private Transform viewmodelCamera;

    [Header("First person, seen from the camera: X = right, Y = up, Z = forwards")]
    [SerializeField] private Vector3 bowSpot = new(-0.03f, -0.17f, 0.56f);
    [SerializeField] private float bowTilt = 42f;
    [Tooltip("How far above the fist the arrow is while it's on the string, so the hands don't cover it")]
    [SerializeField] private float arrowLift = 0.05f;
    [Header("What others see, from the eyes")]
    [SerializeField] private Vector3 bodyBowSpot = new(-0.06f, -0.12f, 0.62f);
    [SerializeField] private float bodyBowTilt = 12f;
    [Header("Feel")]
    [Tooltip("How far the string is pulled back in first person, and for others")]
    [SerializeField] private float pullLength = 0.2f;
    [SerializeField] private float bodyPullLength = 0.34f;
    [SerializeField] private float raiseTime = 0.14f;
    [Tooltip("Seconds the bow stays up after a shot")]
    [SerializeField] private float stayUp = 0.3f;
    [SerializeField] private float daggerTime = 0.55f;
    [Tooltip("How much a full draw zooms in, in degrees")]
    [SerializeField] private float zoom = 14f;

    private readonly NetworkVariable<bool> drawing = new();

    private PlayerNetwork net;
    private PlayerHeldItems items;
    private PowerController powers;
    private Movement movement;
    private Health health;
    private PlayerDisarm disarm;
    private Tempo tempo;

    // Server only
    private DrawBowEffect settings;
    private int drawSlot;
    private float drawn, readyAt;

    // Every client
    private DrawBowEffect shownSettings;
    private bool searched;
    private float raised, pulled, upUntil, shotAt = -10f, arrowAt, daggerUntil;
    private readonly BowView[] bows = new BowView[2];          // others see the first, the player themselves the second
    private readonly BowHandView[] arrows = new BowHandView[2];
    private readonly Quaternion[] bowHome = new Quaternion[2], arrowHome = new Quaternion[2];
    private readonly Vector3[] arrowSpot = new Vector3[2];

    // How far the string is pulled, 0 to 1. The server's own is exact, the others only look right.
    public float Drawn => IsServer ? drawn : pulled;
    public float ZoomedBy => zoom * Mathf.SmoothStep(0f, 1f, pulled) * raised;

    private bool CanUse => !health.IsDead && movement.CanAct && !disarm.IsTaken(0) && !disarm.IsTaken(1);

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        items = GetComponent<PlayerHeldItems>();
        powers = GetComponent<PowerController>();
        movement = GetComponent<Movement>();
        health = GetComponent<Health>();
        disarm = GetComponent<PlayerDisarm>();
        tempo = GetComponent<Tempo>();
        net.ServerInputProcessed += OnServerInput;
        net.ClientEventReceived += OnPlayerEvent;
    }

    public override void OnDestroy()
    {
        net.ServerInputProcessed -= OnServerInput;
        net.ClientEventReceived -= OnPlayerEvent;
        base.OnDestroy();
    }

    // ---------------- Server ----------------

    // Called again and again while the button is held
    public bool ServerDraw(DrawBowEffect effect, int slot)
    {
        if (!IsServer || !CanUse) return false;
        if (drawing.Value) return true;
        if (Time.time < readyAt) return false;
        settings = effect;
        drawSlot = slot;
        drawn = 0f;
        drawing.Value = true;
        movement.ServerSetSlowed(effect.walkSpeed);
        return true;
    }

    // For a shot. Returns how far the string was pulled, or -1 if the bow isn't there.
    public float ServerRelease(float nextArrow)
    {
        if (!IsServer || !CanUse) return -1f;
        float power = drawing.Value ? drawn : 0f;
        StopDrawing();
        readyAt = Time.time + nextArrow;
        ShotRpc(nextArrow);
        return power;
    }

    // The hand is needed for something else
    public void ServerInterrupt(float seconds)
    {
        StopDrawing();
        readyAt = Mathf.Max(readyAt, Time.time + seconds);
    }

    private void StopDrawing()
    {
        if (!drawing.Value) return;
        drawing.Value = false;
        drawn = 0f;
        movement.ServerSetSlowed(1f);
    }

    private void OnServerInput(InputPayload input)
    {
        if (drawing.Value && !input.buttons.Has(drawSlot % 2 == 0 ? Buttons.LeftClick : Buttons.RightClick)) StopDrawing();
    }

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned || !drawing.Value) return;
        if (!CanUse) StopDrawing();
        else drawn = Mathf.Min(1f, drawn + Time.fixedDeltaTime * tempo.Pace / settings.drawTime);
    }

    // ---------------- Every client ----------------

    [Rpc(SendTo.ClientsAndHost)]
    private void ShotRpc(float nextArrow)
    {
        shotAt = Time.time;
        upUntil = Time.time + stayUp;
        arrowAt = Time.time + nextArrow * 0.7f;   // there again just before it can be used
        raised = 1f;
        pulled = 0f;
    }

    private void OnPlayerEvent(PlayerEvent e, Vector3 data)
    {
        if (e == PlayerEvent.ShotFired && Mathf.RoundToInt(data.x) == BowDaggerEffect.ArmSlot) daggerUntil = Time.time + daggerTime;
    }

    private void FindBow()
    {
        searched = true;
        var loadout = GetComponent<PlayerLoadout>();
        for (int slot = 0; slot < 4; slot++)
        {
            Power power = PowerController.PowerAt(slot < 2 ? loadout.leftArm : loadout.rightArm, slot % 2);
            if (power == null || power.effects == null) continue;
            foreach (PowerEffect effect in power.effects)
                if (effect is DrawBowEffect draw) shownSettings = draw;
        }
    }

    private void LateUpdate()
    {
        if (!IsSpawned || !items.Ready) return;
        if (!searched) FindBow();
        if (shownSettings == null) return;

        bool stabbing = Time.time < daggerUntil;
        bool up = !stabbing && !health.IsDead && (drawing.Value || Time.time < upUntil);
        raised = Mathf.MoveTowards(raised, up ? 1f : 0f, Time.deltaTime / raiseTime);
        pulled = drawing.Value ? Mathf.MoveTowards(pulled, 1f, Time.deltaTime * tempo.Pace / shownSettings.drawTime) : Mathf.MoveTowards(pulled, 0f, Time.deltaTime * 8f);

        float size = transform.lossyScale.x;
        Quaternion aim = Quaternion.Euler(net.Pitch.Value, transform.eulerAngles.y, 0f);
        Pose(0, powers.EyePosition, aim, bodyBowSpot * size, bodyBowTilt, bodyPullLength * size, stabbing);
        if (net.IsOwner) Pose(1, viewmodelCamera.position, viewmodelCamera.rotation, bowSpot * size, bowTilt, pullLength * size, stabbing);
    }

    private void Pose(int view, Vector3 eye, Quaternion aim, Vector3 spot, float tilt, float pull, bool stabbing)
    {
        HeldItem bowItem = items.Item(0, view == 1), arrowItem = items.Item(1, view == 1);
        if (bowItem == null || arrowItem == null) return;
        if (bows[view] == null)
        {
            bows[view] = bowItem.GetComponent<BowView>();
            arrows[view] = arrowItem.GetComponent<BowHandView>();
            bowHome[view] = bowItem.transform.localRotation;
            arrowHome[view] = arrowItem.transform.localRotation;
            arrowSpot[view] = arrowItem.transform.localPosition;
        }
        BowView bow = bows[view];
        arrows[view].Show(!stabbing && Time.time >= arrowAt, stabbing);
        bowItem.transform.localRotation = bowHome[view];
        arrowItem.transform.localRotation = arrowHome[view];
        arrowItem.transform.localPosition = arrowSpot[view];

        float weight = Mathf.SmoothStep(0f, 1f, raised);
        if (weight <= 0f) { bow.SetString(bow.Rest); return; }

        // Both fists on the line of the arrow, the bow in front
        Quaternion facing = aim * Quaternion.AngleAxis(-tilt, Vector3.forward);
        Vector3 bowAt = eye + aim * spot;
        float scale = bowItem.transform.lossyScale.x;
        Vector3 stringAt = bowAt + facing * (bow.Nock * scale) - facing * Vector3.forward * (pull * Mathf.SmoothStep(0f, 1f, pulled));

        Vector3 right = aim * Vector3.right, down = aim * Vector3.down;
        Hold(0, view, bowItem.transform, bowAt, facing, down - right * 0.6f, weight);
        Hold(1, view, arrowItem.transform, stringAt, facing, right + down * 0.35f, weight);

        bowItem.transform.rotation = Quaternion.Slerp(bowItem.transform.rotation, facing, weight);
        Quaternion along = facing * Quaternion.Euler(90f, 0f, 0f);   // its Y points at the target
        arrowItem.transform.rotation = Quaternion.Slerp(arrowItem.transform.rotation, along, weight);
        if (view == 1) arrowItem.transform.position += aim * Vector3.up * (arrowLift * scale * weight);

        // The string is in the fingers while drawing, and shakes after a shot
        Vector3 middle = bow.Rest;
        if (drawing.Value) middle = Vector3.Lerp(middle, bow.transform.InverseTransformPoint(arrowItem.transform.position), weight);
        else middle.z += 0.05f * Mathf.Exp(-14f * (Time.time - shotAt)) * Mathf.Cos((Time.time - shotAt) * 90f);
        bow.SetString(middle);
    }

    // The item sits in the fist, a bit in front of the wrist, so the wrist goes a bit behind the spot
    private void Hold(int hand, int view, Transform item, Vector3 at, Quaternion facing, Vector3 elbow, float weight)
    {
        Transform bone = items.HandBone(hand, view == 1);
        Quaternion rotation = facing * Quaternion.Inverse(HeldItem.Facing(hand));
        Vector3 fist = bone.InverseTransformPoint(item.position) * bone.lossyScale.x;
        ArmReach.Reach(bone, at - rotation * fist, rotation, elbow, weight);
    }
}
