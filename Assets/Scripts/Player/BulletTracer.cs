using UnityEngine;

// A short streak that flies from the gun to where the bullet hit. It has left the gun a moment after the shot,
// so nothing stays behind in the air when the shooter moves. Cosmetic only: every client has its own.
[RequireComponent(typeof(LineRenderer))]
[DefaultExecutionOrder(1000)]   // after the camera and animations have moved the gun
public class BulletTracer : MonoBehaviour
{
    [Tooltip("Metres per second")]
    [SerializeField, Min(1f)] private float speed = 220f;
    [Tooltip("Metres")]
    [SerializeField, Min(0.1f)] private float length = 5f;
    [Tooltip("Metres in front of the gun where it becomes visible")]
    [SerializeField, Min(0f)] private float gap = 0.6f;

    private LineRenderer line;
    private float width, flown, size;
    private System.Func<Vector3> muzzle;   // null once it has left the gun
    private Vector3 start, end;

    private void Awake()
    {
        line = GetComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.positionCount = 2;
        width = line.widthMultiplier;
    }

    // playerSize: a big player's bullets look bigger
    public void Fire(System.Func<Vector3> from, Vector3 to, float playerSize)
    {
        muzzle = from;
        end = to;
        size = playerSize;
        line.enabled = false;   // until it knows where the gun is this frame
        gameObject.SetActive(true);
    }

    private void LateUpdate()
    {
        if (muzzle != null)
        {
            start = muzzle();
            muzzle = null;
            flown = gap * size;
        }
        else flown += speed * Time.deltaTime;

        float distance = Vector3.Distance(start, end);
        if (flown >= distance) { gameObject.SetActive(false); return; }

        Vector3 way = (end - start) / distance;
        line.SetPosition(0, start + way * flown);
        line.SetPosition(1, start + way * Mathf.Min(flown + length * size, distance));
        line.widthMultiplier = width * size;
        line.enabled = true;
    }
}
