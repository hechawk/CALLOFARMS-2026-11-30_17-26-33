using UnityEngine;

// The look of a ray. Put it on a prefab with LineRenderers and assign that prefab to a Power.
// Cosmetic only: every client has its own copy, so it needs no NetworkObject.
[DefaultExecutionOrder(1000)]   // after the camera and animations have moved the hand
public class PowerBeam : MonoBehaviour
{
    [SerializeField] private LineRenderer[] straight;   // drawn directly from hand to target
    [SerializeField] private LineRenderer spiral;       // optional, winds around the ray

    [SerializeField] private Transform impact;          // optional, a glow facing the camera at the end point

    [Header("Shape")]
    [SerializeField, Range(0f, 1f)] private float widthAtHand = 0.6f;
    [SerializeField] private float taperLength = 2f;    // metres until it reaches full width

    [Header("Timing")]
    [SerializeField] private float holdTime = 0.2f;     // stays this long after the last shot
    [SerializeField] private float fadeTime = 0.2f;

    [Header("Spiral")]
    [SerializeField] private float spiralRadius = 0.12f;
    [SerializeField] private float turnsPerMeter = 0.6f;
    [Tooltip("Turns per second. Positive travels towards the target, negative towards the hand.")]
    [SerializeField] private float spiralSpeed = 3f;

    private const int MaxSpiralPoints = 300;

    private System.Func<Vector3> start;
    private Vector3 end;
    private float lastFired;
    private float[] widths;
    private float spiralWidth;
    private Vector3[] points;
    private Vector3 impactSize;

    private void Awake()
    {
        widths = new float[straight.Length];
        for (int i = 0; i < straight.Length; i++) widths[i] = straight[i].widthMultiplier;
        if (spiral != null) spiralWidth = spiral.widthMultiplier;
        if (impact != null) impactSize = impact.localScale;
        points = new Vector3[MaxSpiralPoints];
    }

    // Call again while it's showing to keep it alive, so held powers get one steady ray
    public void Fire(System.Func<Vector3> from, Vector3 to)
    {
        start = from;
        end = to;
        lastFired = Time.time;
        gameObject.SetActive(true);
        Draw();
    }

    private void LateUpdate() => Draw();

    private void Draw()
    {
        float strength = 1f - Mathf.Clamp01((Time.time - lastFired - holdTime) / Mathf.Max(0.01f, fadeTime));
        if (strength <= 0f)
        {
            gameObject.SetActive(false);
            return;
        }

        Vector3 from = start();
        float taper = Mathf.Clamp(taperLength / Mathf.Max(0.01f, Vector3.Distance(from, end)), 0.001f, 0.9f);
        float slope = (1f - widthAtHand) / taper;
        var shape = new AnimationCurve(new Keyframe(0f, widthAtHand, slope, slope), new Keyframe(taper, 1f, slope, 0f), new Keyframe(1f, 1f, 0f, 0f));

        for (int i = 0; i < straight.Length; i++)
        {
            straight[i].positionCount = 3;
            straight[i].SetPosition(0, from);
            straight[i].SetPosition(1, Vector3.Lerp(from, end, taper));
            straight[i].SetPosition(2, end);
            straight[i].widthCurve = shape;
            straight[i].widthMultiplier = widths[i] * strength;
        }
        if (spiral != null) DrawSpiral(from, strength);
        if (impact != null)
        {
            Vector3 back = (from - end).normalized;
            impact.position = end + back * 0.1f;   // just off the surface
            impact.rotation = Quaternion.LookRotation(-back);
            impact.localScale = impactSize * (strength * (1f + 0.15f * Mathf.Sin(Time.time * 30f)));
        }
    }

    private void DrawSpiral(Vector3 from, float strength)
    {
        Vector3 along = end - from;
        float length = along.magnitude;
        if (length < 0.01f) { spiral.positionCount = 0; return; }

        Quaternion facing = Quaternion.LookRotation(along);
        // Very long rays stop spiralling partway, where it's too far away to notice
        float drawn = Mathf.Min(length, MaxSpiralPoints / (turnsPerMeter * 12f));
        int count = Mathf.Clamp(Mathf.CeilToInt(drawn * turnsPerMeter * 12f), 2, MaxSpiralPoints);

        for (int i = 0; i < count; i++)
        {
            float d = drawn * i / (count - 1);
            float angle = (d * turnsPerMeter - Time.time * spiralSpeed) * Mathf.PI * 2f;
            float radius = spiralRadius * Mathf.Min(1f, 0.7f + d, (length - d) * 2f);   // swirls around the hand, closes in on the target
            points[i] = from + facing * new Vector3(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius, d);
        }
        spiral.positionCount = count;
        spiral.SetPositions(points);
        spiral.widthMultiplier = spiralWidth * strength;
    }
}
