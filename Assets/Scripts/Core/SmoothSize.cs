using UnityEngine;

// Eases a size towards its target, so growing and shrinking don't happen in steps.
public struct SmoothSize
{
    private const float Time = 0.15f;   // higher = slower and softer
    private float speed;

    public float Shown { get; private set; }

    public void Set(float size)
    {
        Shown = size;
        speed = 0f;
    }

    // Call every frame. False if there's nothing left to change.
    public bool MoveTowards(float target)
    {
        if (Shown == target) return false;
        float next = Mathf.SmoothDamp(Shown, target, ref speed, Time);
        if (Mathf.Abs(next - target) < 0.001f) Set(target);
        else Shown = next;
        return true;
    }
}
