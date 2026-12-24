using UnityEngine;

// Moves the first person arms towards the bottom corners so they don't cover the middle of the screen.
// Runs after the animation, so the clips themselves don't change.
public class ViewmodelArmOffset : MonoBehaviour
{
    [SerializeField] private Animator animator;
    [SerializeField] private Transform leftShoulder;
    [SerializeField] private Transform rightShoulder;

    [Header("Metres: X = outwards, Y = up, Z = forwards")]
    [SerializeField] private Vector3 always = new Vector3(0.06f, -0.02f, 0f);
    [Tooltip("Added on top while the hand casts or reaches out for a power. Not for power animations with Follow Aim off.")]
    [SerializeField] private Vector3 whileCasting = new Vector3(0.12f, -0.07f, 0f);
    [SerializeField] private float blendTime = 0.1f;

    private PlayerAnimator playerAnimator;
    private PlayerHeldItems items;
    private readonly Vector3[] itemOffset = new Vector3[2];
    private readonly float[] casting = new float[2];
    private readonly Vector3[] animated = new Vector3[2];
    private readonly Vector3[] written = new Vector3[2];

    private void Awake()
    {
        playerAnimator = GetComponentInParent<PlayerAnimator>();
        items = GetComponentInParent<PlayerHeldItems>();
    }

    private void LateUpdate()
    {
        Move(0, leftShoulder, -1f);
        Move(1, rightShoulder, 1f);
    }

    private void Move(int hand, Transform shoulder, float side)
    {
        bool isCasting = playerAnimator.IsAimingPower(hand, animator);
        casting[hand] = Mathf.MoveTowards(casting[hand], isCasting ? 1f : 0f, Time.deltaTime / Mathf.Max(0.01f, blendTime));

        // If the animator didn't write the bone this frame, start from its last real position so offsets never add up
        if (shoulder.localPosition != written[hand]) animated[hand] = shoulder.localPosition;
        else shoulder.localPosition = animated[hand];

        Vector3 wanted = items != null ? items.FirstPersonOffset(hand) : Vector3.zero;
        itemOffset[hand] = Vector3.Lerp(itemOffset[hand], wanted, 1f - Mathf.Exp(-12f * Time.deltaTime));

        Vector3 offset = always + itemOffset[hand] + whileCasting * Mathf.SmoothStep(0f, 1f, casting[hand]);
        offset.x *= side;
        shoulder.position += transform.TransformVector(offset);   // this object lines up with the camera
        written[hand] = shoulder.localPosition;
    }
}
