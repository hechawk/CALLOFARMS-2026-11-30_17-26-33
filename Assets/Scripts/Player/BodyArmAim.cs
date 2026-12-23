using UnityEngine;

// Points the third person arms where the player looks, while they hold a gun or use a power.
// Runs on every client, after the animation, so the clips themselves can all be made looking straight ahead.
[DefaultExecutionOrder(110)]   // after PlayerAnimator and PlayerGuns, before the rays read the hand position
public class BodyArmAim : MonoBehaviour
{
    [Header("Left, right")]
    [SerializeField] private Transform[] upperArms;
    [SerializeField] private Transform[] hands;

    [Tooltip("How far a gun arm can tilt up or down")]
    [SerializeField, Range(0f, 85f)] private float maxGunTilt = 70f;
    [Tooltip("Higher = the arm reaches the aim direction sooner")]
    [SerializeField] private float speed = 14f;

    [Header("Powers: how stretched out the arm is when it starts and finishes lining up with the aim")]
    [SerializeField, Range(0f, 1f)] private float straightenFrom = 0.5f;
    [SerializeField, Range(0f, 1f)] private float straightenFull = 0.8f;

    private PlayerNetwork net;
    private PlayerAnimator playerAnimator;
    private PlayerGuns guns;
    private Health health;

    private readonly float[] tilt = new float[2];
    private readonly float[] straighten = new float[2];
    private readonly float[] armLength = new float[2];
    private readonly Quaternion[] animated = new Quaternion[2];
    private readonly Quaternion[] written = new Quaternion[2];

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        playerAnimator = GetComponent<PlayerAnimator>();
        guns = GetComponent<PlayerGuns>();
        health = GetComponent<Health>();

        // Bone lengths never change, apart from the player being resized
        for (int hand = 0; hand < 2; hand++)
        {
            float length = 0f;
            for (Transform t = hands[hand]; t != upperArms[hand]; t = t.parent) length += Vector3.Distance(t.position, t.parent.position);
            armLength[hand] = length / transform.lossyScale.x;
        }
    }

    private void LateUpdate()
    {
        if (!net.IsSpawned) return;
        for (int hand = 0; hand < 2; hand++) Aim(hand);
    }

    private void Aim(int hand)
    {
        Transform arm = upperArms[hand];
        bool casting = !health.IsDead && playerAnimator.IsAimingPower(hand);
        bool gun = !casting && !health.IsDead && guns.IsPointing(hand);

        float blend = 1f - Mathf.Exp(-speed * Time.deltaTime);
        float pitch = net.Pitch.Value;
        float target = casting ? pitch : gun ? Mathf.Clamp(pitch, -maxGunTilt, maxGunTilt) : 0f;
        tilt[hand] = Mathf.Lerp(tilt[hand], target, blend);
        straighten[hand] = Mathf.Lerp(straighten[hand], casting ? 1f : 0f, blend);

        // If the animator didn't write the bone this frame (off screen), start from its last real pose so tilts never add up
        if (arm.localRotation != written[hand]) animated[hand] = arm.localRotation;
        else arm.localRotation = animated[hand];

        Quaternion look = Quaternion.AngleAxis(tilt[hand], transform.right);
        arm.rotation = look * arm.rotation;

        // The clips reach out slightly to the side. Once the arm is stretched out, line it up exactly.
        // A bent or pulled back arm is left alone, so wind-ups keep their shape.
        Vector3 aim = look * transform.forward;
        Vector3 reach = hands[hand].position - arm.position;
        float stretched = Vector3.Dot(reach, aim) / (armLength[hand] * transform.lossyScale.x);
        float amount = straighten[hand] * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(straightenFrom, straightenFull, stretched));
        if (amount > 0.001f)
            arm.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(reach, aim), amount) * arm.rotation;

        written[hand] = arm.localRotation;
    }
}
