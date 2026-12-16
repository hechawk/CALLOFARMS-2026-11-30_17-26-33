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
}