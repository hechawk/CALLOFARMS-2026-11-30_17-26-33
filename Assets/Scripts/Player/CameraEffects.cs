using UnityEngine;

public class CameraEffects : MonoBehaviour
{
    [SerializeField] private Movement movement;
    [SerializeField] private Camera cam;

    [Header("Speeds (match Movement)")]
    [SerializeField] private float walkSpeed = 5f;
    [SerializeField] private float sprintSpeed = 10f;

    [Header("Bob")]
    [SerializeField] private float bobFrequency = 1.6f;   // radians per metre travelled
    [SerializeField] private float bobY = 0.04f;
    [SerializeField] private float bobX = 0.02f;

    [Header("Tilt and FOV")]
    [SerializeField] private float tiltDegrees = 2f;
    [SerializeField] private float baseFov = 80f;
    [SerializeField] private float sprintFovBoost = 8f;
    [SerializeField] private PowerController powers;   // optional

    [Header("Landing")]
    [SerializeField] private float landingDipPerSpeed = 0.01f;
    [SerializeField] private float maxLandingDip = 0.15f;

    private PlayerGuns guns;
    private PlayerScope scope;
    private PlayerBow bow;
    private Vector3 basePos;
    private float phase, bobBlend, tilt, fovBoost;
    private float landOffset, landVel, fallSpeed;
    private bool wasGrounded = true;

    private void Awake()
    {
        basePos = transform.localPosition;
        if (powers == null) return;
        guns = powers.GetComponent<PlayerGuns>();
        scope = powers.GetComponent<PlayerScope>();
        bow = powers.GetComponent<PlayerBow>();
    }

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        Vector3 vel = movement.HorizontalVelocity;              // world space
        float speed = vel.magnitude;
        Vector3 local = movement.transform.InverseTransformDirection(vel);
        bool grounded = movement.Grounded;

        // Head bob, driven by distance travelled
        if (grounded) phase += speed * bobFrequency * dt;
        float target = grounded ? Mathf.Clamp01(speed / walkSpeed) : 0f;
        bobBlend = Mathf.MoveTowards(bobBlend, target, dt * 6f);
        Vector3 bob = new Vector3(Mathf.Cos(phase) * bobX, Mathf.Sin(phase * 2f) * bobY, 0f) * bobBlend;

        // Landing dip, scaled by how fast you were falling
        if (!grounded) fallSpeed = Mathf.Min(fallSpeed, movement.VerticalVelocity);
        if (grounded && !wasGrounded)
        {
            landOffset = -Mathf.Min(-fallSpeed * landingDipPerSpeed, maxLandingDip);
            landVel = 0f;
            fallSpeed = 0f;
        }
        wasGrounded = grounded;
        landOffset = Mathf.SmoothDamp(landOffset, 0f, ref landVel, 0.15f);

        // Strafe tilt
        float tiltTarget = -(local.x / walkSpeed) * tiltDegrees;
        tilt = Mathf.Lerp(tilt, tiltTarget, 1f - Mathf.Exp(-10f * dt));

        // FOV kick
        float fovTarget = sprintFovBoost * Mathf.InverseLerp(walkSpeed, sprintSpeed, speed);
        GunView aimed = powers != null ? guns.Held(powers.AimingHand) : null;
        if (scope != null && scope.Fov > 0f) fovTarget = scope.Fov - baseFov;
        else if (aimed != null) fovTarget = aimed.AimFov - baseFov;
        else if (bow != null && bow.ZoomedBy > 0f) fovTarget = -bow.ZoomedBy;
        fovBoost = Mathf.Lerp(fovBoost, fovTarget, 1f - Mathf.Exp(-(fovTarget < 0f || fovBoost < 0f ? 14f : 6f) * dt));
        cam.fieldOfView = baseFov + fovBoost;

        transform.localPosition = basePos + bob + new Vector3(0f, landOffset, 0f);
        transform.localRotation = Quaternion.Euler(0f, 0f, tilt);
    }
}