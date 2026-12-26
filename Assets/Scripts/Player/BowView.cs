using UnityEngine;

// On the bow's held item. Stretches the string, which is made of two thin cylinders, to where it's pulled.
// Built like any held item: Y up, Z towards the target, the grip at the centre.
public class BowView : MonoBehaviour
{
    [Tooltip("From the top and from the bottom of the bow to the middle of the string")]
    [SerializeField] private Transform upperString;
    [SerializeField] private Transform lowerString;
    [SerializeField] private Vector3 top = new(0f, 0.5f, -0.16f);
    [SerializeField] private Vector3 bottom = new(0f, -0.5f, -0.16f);

    [Tooltip("How far above the grip the arrow lies, so it goes over the hand")]
    [SerializeField] private float arrowHeight = 0.055f;

    public Vector3 Rest => (top + bottom) * 0.5f;
    public Vector3 Nock => Rest + Vector3.up * arrowHeight;

    // In the bow's own space
    public void SetString(Vector3 middle)
    {
        Stretch(upperString, top, middle);
        Stretch(lowerString, bottom, middle);
    }

    private static void Stretch(Transform cylinder, Vector3 from, Vector3 to)
    {
        cylinder.localPosition = (from + to) * 0.5f;
        cylinder.localRotation = Quaternion.FromToRotation(Vector3.up, to - from);
        cylinder.localScale = new Vector3(cylinder.localScale.x, Vector3.Distance(from, to) * 0.5f, cylinder.localScale.z);
    }
}
