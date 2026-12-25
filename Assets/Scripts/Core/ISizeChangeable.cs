using UnityEngine;

public interface ISizeChangeable
{
    void ServerChangeScale(in SizeInfo info);
}

public struct SizeInfo
{
    public float sizeStep;
    public float maxSize;
    public float minSize;

    // Goes all the way to the limit, but never pulls back something that is already past it
    public readonly float Apply(float size) => sizeStep > 0f
        ? Mathf.Max(size, Mathf.Min(size + sizeStep, maxSize))
        : Mathf.Min(size, Mathf.Max(size + sizeStep, minSize));
}