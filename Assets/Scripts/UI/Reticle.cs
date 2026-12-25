using UnityEngine;
using UnityEngine.UI;

// Draws four lines around the middle, and optionally a dot. Used for the crosshair, and turned 45 degrees for the hit marker.
// All sizes are in pixels.
[RequireComponent(typeof(CanvasRenderer))]
public class Reticle : MaskableGraphic
{
    [Tooltip("From the middle to where the lines start")]
    [SerializeField, Min(0f)] private float gap = 6f;
    [SerializeField, Min(0f)] private float length = 10f;
    [SerializeField, Min(0f)] private float thickness = 2f;
    [Tooltip("0 = no dot")]
    [SerializeField, Min(0f)] private float dot = 2f;
    [SerializeField] private float angle = 0f;

    [Header("Edge, so it shows up on bright backgrounds")]
    [SerializeField, Min(0f)] private float outline = 1f;
    [SerializeField] private Color outlineColor = new(0f, 0f, 0f, 0.6f);
    [Tooltip("Smooths slanted lines. Leave at 0 for straight ones, so they stay sharp.")]
    [SerializeField, Min(0f)] private float softness = 0f;

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Color edge = outlineColor;
        edge.a *= color.a;
        if (outline > 0f) Draw(vh, outline, edge);   // behind
        Draw(vh, 0f, color);
    }

    private void Draw(VertexHelper vh, float grow, Color tint)
    {
        for (int i = 0; i < 4; i++)
        {
            float turn = (angle + i * 90f) * Mathf.Deg2Rad;
            var along = new Vector2(Mathf.Cos(turn), Mathf.Sin(turn));
            Bar(vh, along * (gap + length * 0.5f), along, length * 0.5f + grow, thickness * 0.5f + grow, tint);
        }
        if (dot > 0f) Bar(vh, Vector2.zero, Vector2.right, dot * 0.5f + grow, dot * 0.5f + grow, tint);
    }

    private void Bar(VertexHelper vh, Vector2 middle, Vector2 along, float halfLength, float halfWidth, Color tint)
    {
        int first = vh.currentVertCount;
        AddCorners(vh, middle, along, halfLength, halfWidth, tint);
        vh.AddTriangle(first, first + 1, first + 2);
        vh.AddTriangle(first, first + 2, first + 3);
        if (softness <= 0f) return;

        // A rim that fades out
        AddCorners(vh, middle, along, halfLength + softness, halfWidth + softness, new Color(tint.r, tint.g, tint.b, 0f));
        for (int i = 0; i < 4; i++)
        {
            int next = (i + 1) % 4;
            vh.AddTriangle(first + i, first + 4 + i, first + 4 + next);
            vh.AddTriangle(first + i, first + 4 + next, first + next);
        }
    }

    private void AddCorners(VertexHelper vh, Vector2 middle, Vector2 along, float halfLength, float halfWidth, Color tint)
    {
        middle += rectTransform.rect.center;
        Vector2 a = along * halfLength, b = new Vector2(-along.y, along.x) * halfWidth;
        vh.AddVert(middle - a - b, tint, Vector4.zero);
        vh.AddVert(middle - a + b, tint, Vector4.zero);
        vh.AddVert(middle + a + b, tint, Vector4.zero);
        vh.AddVert(middle + a - b, tint, Vector4.zero);
    }
}
