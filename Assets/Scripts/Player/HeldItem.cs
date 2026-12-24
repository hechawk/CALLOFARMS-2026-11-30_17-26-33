using UnityEngine;

// On the prefab of something an arm carries that isn't a gun. Cosmetic only: no networking, colliders or damage.
// Build it standing upright: the handle at the centre of the prefab, Y pointing up and Z forwards. The left hand is mirrored by itself.
public class HeldItem : MonoBehaviour
{
    [Tooltip("How the arm holds it: only idle, walk, run and draw are used. Empty = the normal hold.")]
    [SerializeField] private GunAnimations animations;

    [Header("Fine tuning, for the right hand")]
    [Tooltip("Metres: X = away from the body, Y = up, Z = forwards")]
    [SerializeField] private Vector3 position;
    [Tooltip("Degrees. X = tilt forwards, e.g. 35 for a knife")]
    [SerializeField] private Vector3 rotation;

    private static readonly Vector3 Fist = new Vector3(0f, 0.125f, 0.045f);   // middle of the closed hand, in the hand bone's axes

    [Tooltip("Optional. How the arm is held while the item is out of the hand, e.g. holding a rope")]
    [SerializeField] private ArmAnimations awayPose;
    public GunAnimations Animations => animations;
    public ArmAnimations AwayPose => awayPose;

    // hand: 0 = left, 1 = right. playerScale: the player's current size, so the item grows and shrinks with them.
    public void AttachTo(Transform handBone, int hand, float playerScale)
    {
        // The hold clips keep the thumb on top, with the knuckles facing forwards
        Quaternion facing = Quaternion.LookRotation(Vector3.up, hand == 0 ? Vector3.right : Vector3.left);
        Vector3 offset = position;
        Quaternion turn = Quaternion.Euler(rotation);
        if (hand == 0)
        {
            offset.x = -offset.x;
            turn = new Quaternion(turn.x, -turn.y, -turn.z, turn.w);
        }

        transform.SetParent(handBone, false);
        float boneScale = handBone.lossyScale.x / playerScale;   // the skeleton was imported at 100x
        transform.localScale = Vector3.one / boneScale;
        transform.localPosition = (Fist + facing * offset) / boneScale;
        transform.localRotation = facing * turn;
    }

    public void Show(bool visible) => gameObject.SetActive(visible);
}
