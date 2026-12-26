using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.Netcode.Components;

public class PlayerLook : MonoBehaviour
{
    [SerializeField] Transform pitchPivot;
    [SerializeField] Camera cam;
    [SerializeField] AudioListener listener;
    [SerializeField] float sensitivity = 0.1f;
    [SerializeField] float minPitch = -85f, maxPitch = 85f;

    const float NormalAimFov = 60f;

    PlayerNetwork net;
    NetworkTransform netTransform;
    Health health;
    PowerBeams beams;

    public float Yaw { get; private set; }     // owner: accumulated look
    public float Pitch { get; private set; }
    public Camera Camera => cam;

    [Header("Steering a flying hand")]
    [Tooltip("The camera starts following it once it's this far away")]
    [SerializeField] float followFrom = 4f;
    [SerializeField] float followDistance = 3f, followHeight = 0.7f;
    [Tooltip("Seconds to get there, and to come back")]
    [SerializeField] float followTime = 0.25f;

    // Owner: while a hand is being steered the mouse turns the hand and the player keeps looking the same way
    StretchFist steered;
    Vector2 steer;                             // pitch and yaw

    bool following;
    float away;                                // camera: 0 = first person, 1 = behind the hand
    float clearDistance;
    Vector3 followPosition;
    Quaternion followRotation;
    bool bodyShown;
    readonly List<Renderer> shownBody = new();

    public void StartSteering(StretchFist fist)
    {
        steered = fist;
        steer = new Vector2(Pitch, Yaw);
        following = false;
    }

    public void StopSteering(StretchFist fist)
    {
        if (steered == fist) steered = null;
    }

    // Owner: after being put somewhere else
    public void LookTowards(float yaw)
    {
        Yaw = yaw;
        Pitch = 0f;
        kick = kickBack = Vector2.zero;
    }

    // Owner: a gun's recoil. Most of it comes back by itself.
    public void Kick(Vector2 degrees)
    {
        kick += new Vector2(degrees.x, Random.Range(-degrees.y, degrees.y));
    }

    const float KickReturns = 0.7f;
    Vector2 kick, kickBack;    // still to come, and to be undone

    void ApplyKick(float lookedDown)
    {
        Vector2 now = kick * (1f - Mathf.Exp(-35f * Time.deltaTime));
        kick -= now;
        kickBack += now * KickReturns;
        kickBack.x = Mathf.Max(0f, kickBack.x - Mathf.Max(0f, lookedDown));   // already pulled down with the mouse
        Vector2 back = kickBack * (1f - Mathf.Exp(-7f * Time.deltaTime));
        kickBack -= back;
        Pitch = Mathf.Clamp(Pitch - now.x + back.x, minPitch, maxPitch);
        Yaw += now.y - back.y;
    }

    InputSystem_Actions controls;

    void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        net.Spawned += OnSpawned;
        net.Despawned += OnDespawned;
        net.CollectInput += OnCollectInput;
        net.ServerInputProcessed += OnServerInput;
        netTransform = GetComponent<NetworkTransform>();
        health = GetComponent<Health>();
        beams = GetComponent<PowerBeams>();
        controls = new InputSystem_Actions();
    }

    void OnSpawned()
    {
        if (net.IsOwner)
        {
            controls.Player.Enable();
            cam.enabled = true;
            listener.enabled = true;
            Yaw = transform.eulerAngles.y;
            Cursor.lockState = CursorLockMode.Locked;
        }
        if (net.IsOwner && !net.IsServer)
        {
            netTransform.enabled = false;
        }
    }

    void OnDespawned()
    {
        controls.Player.Disable();

        if (net.IsOwner)
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }

    void OnDestroy()
    {
        net.Spawned -= OnSpawned;
        net.Despawned -= OnDespawned;
        net.CollectInput -= OnCollectInput;
        net.ServerInputProcessed -= OnServerInput;

        controls.Player.Disable();
        controls.Dispose();
    }

    void OnCollectInput(ref InputPayload input)
    {
        input.yaw = Yaw;
        input.pitch = Pitch;
        input.steering = steered != null;
        input.steer = steer;
    }

    // Server writes the pitch to the hub; everyone else reads it from there to tilt the head.
    void OnServerInput(InputPayload input)
        => net.Pitch.Value = Mathf.Clamp(input.pitch, minPitch, maxPitch);

    void Update()
    {
        if (net.IsOwner)
        {
            // Mouse delta is already per frame, so don't multiply by deltaTime.
            Vector2 look = PauseMenu.IsOpen ? Vector2.zero : controls.Player.Look.ReadValue<Vector2>() * (sensitivity * Mathf.Min(1f, cam.fieldOfView / NormalAimFov));   // slower through a scope
            if (steered != null)
                steer = new Vector2(Mathf.Clamp(steer.x - look.y, minPitch, maxPitch), steer.y + look.x);
            else
            {
                Yaw += look.x;
                Pitch = Mathf.Clamp(Pitch - look.y, minPitch, maxPitch);
                ApplyKick(-look.y);
            }

            transform.rotation = Quaternion.Euler(0f, Yaw, 0f);
            pitchPivot.localRotation = Quaternion.Euler(Pitch, 0f, 0f);
        }
        else
        {
            pitchPivot.localRotation = Quaternion.Euler(net.Pitch.Value, 0f, 0f);
        }
    }

    void LateUpdate()
    {
        if (net.IsOwner && (steered != null || away > 0f)) FollowHand();
    }

    void FollowHand()
    {
        Transform view = cam.transform, firstPerson = view.parent;
        if (health.IsDead) away = 0f;
        else
        {
            if (steered != null) PlaceBehindHand(firstPerson.position);
            away = Mathf.MoveTowards(away, steered != null && following ? 1f : 0f, Time.deltaTime / Mathf.Max(0.01f, followTime));
        }

        if (away <= 0f)
        {
            view.localPosition = Vector3.zero;
            view.localRotation = Quaternion.identity;
            ShowBody(false);
            return;
        }

        float t = Mathf.SmoothStep(0f, 1f, away);
        view.SetPositionAndRotation(
            Vector3.Lerp(firstPerson.position, followPosition, t),
            Quaternion.Slerp(firstPerson.rotation, followRotation, t));
        ShowBody(Vector3.Distance(view.position, firstPerson.position) > 0.9f * transform.lossyScale.x);
    }

    void PlaceBehindHand(Vector3 head)
    {
        float size = steered.Size;
        Vector3 hand = steered.ShownPosition;
        if (!following)
        {
            if (!steered.CameraFollows || Vector3.Distance(hand, head) < followFrom * Mathf.Lerp(1f, size, 0.5f)) return;
            following = true;
            clearDistance = 0f;
        }

        // Above the arm, which is right behind the hand
        Vector3 forward = Quaternion.Euler(steer.x, steer.y, 0f) * Vector3.forward;
        Vector3 back = (Vector3.up * followHeight - forward * followDistance) * size;
        float clear = back.magnitude;
        int scenery = ~((1 << gameObject.layer) | (1 << 2));
        if (Physics.SphereCast(hand, 0.2f, back.normalized, out RaycastHit wall, clear, scenery, QueryTriggerInteraction.Ignore)) clear = wall.distance;
        clearDistance = away <= 0f ? clear : Mathf.Min(clear, clearDistance + 12f * Time.deltaTime);   // eases out again after a wall

        followPosition = hand + back.normalized * clearDistance;
        followRotation = Quaternion.LookRotation(hand + forward * (12f * size) - followPosition);      // the crosshair is where it's going
    }

    // The player's own body is only a shadow in first person, but from the hand they can look back at it
    void ShowBody(bool show)
    {
        if (show == bodyShown) return;
        bodyShown = show;
        beams.SetViewedFromAway(show);
        if (show)
            foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
            {
                if (r.shadowCastingMode != ShadowCastingMode.ShadowsOnly) continue;
                r.shadowCastingMode = ShadowCastingMode.On;
                shownBody.Add(r);
            }
        else
        {
            foreach (Renderer r in shownBody)
                if (r != null) r.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            shownBody.Clear();
        }
    }
}