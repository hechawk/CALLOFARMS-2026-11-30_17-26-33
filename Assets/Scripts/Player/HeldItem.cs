using UnityEngine;

// On the prefab of something an arm carries that isn't a gun. Cosmetic only: no networking, colliders or damage.
// Build it standing upright: the handle at the centre of the prefab, Y pointing up and Z forwards. The left hand is mirrored by itself.
public class HeldItem : MonoBehaviour
{
    [Tooltip("How the arm holds it: only idle, walk, run and draw are used. Empty = the normal hold.")]
    [SerializeField] private GunAnimations animations;

    [Tooltip("Metres: X = outwards, Y = up, Z = forwards. Moves the arm and item in first person only, e.g. down for something big.")]
    [SerializeField] private Vector3 firstPersonArmOffset;

    [Tooltip("The biggest it gets on the player's own screen when it's grown, so they can still see")]
    [SerializeField, Min(1f)] private float firstPersonMaxSize = 10f;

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

    // Only for its poses: the arm is held up, but there's nothing in the hand
    public bool IsEmpty => GetComponentInChildren<Renderer>(true) == null;

    public Vector3 FirstPersonArmOffset => firstPersonArmOffset;

    private Vector3 normalScale, normalPosition;
    private float top;   // how far the item reaches above the hand

    // How an upright item is turned in the hand bone's axes. The hold clips keep the thumb on top, with the knuckles facing forwards.
    public static Quaternion Facing(int hand) => Quaternion.LookRotation(Vector3.up, hand == 0 ? Vector3.right : Vector3.left);

    // hand: 0 = left, 1 = right. playerScale: the player's current size, so the item grows and shrinks with them.
    public void AttachTo(Transform handBone, int hand, float playerScale)
    {
        Quaternion facing = Facing(hand);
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

        normalScale = transform.localScale;
        normalPosition = transform.localPosition;
        top = 0f;
        foreach (MeshFilter mesh in GetComponentsInChildren<MeshFilter>(true))
        {
            Bounds b = mesh.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1));
                top = Mathf.Max(top, transform.InverseTransformPoint(mesh.transform.TransformPoint(corner)).y);
            }
        }
    }

    // 1 = normal. In first person a bigger item grows downwards, so it doesn't fill the player's own view.
    public void SetSize(float size, bool firstPerson)
    {
        if (firstPerson) size = Mathf.Min(size, firstPersonMaxSize);
        transform.localScale = normalScale * size;
        transform.localPosition = normalPosition;
        if (firstPerson && size > 1f) transform.localPosition -= transform.localRotation * Vector3.up * (top * (size - 1f) * normalScale.y);
    }

    public void Show(bool visible) => gameObject.SetActive(visible);
}
