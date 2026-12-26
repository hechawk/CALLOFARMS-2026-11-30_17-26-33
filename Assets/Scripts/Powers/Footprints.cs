using System.Collections.Generic;
using UnityEngine;

// The glowing footsteps a Dog Tracker sees, see PlayerTracker. Only on that player's own client. The oldest are used again.
public class Footprints : MonoBehaviour
{
    private const int Most = 240;
    private const float BiggerFrom = 7f, Biggest = 2.5f;   // metres away, so they can still be seen from far

    private class Print
    {
        public Transform transform;
        public MeshRenderer renderer;
        public Collider ground;
        public Color color;
        public float madeAt;
        public Vector3 scale;
    }

    private static Mesh quad;
    private static readonly int ColorId = Shader.PropertyToID("_Color");

    private readonly List<Print> prints = new();
    private MaterialPropertyBlock block;
    private Material material;
    private Transform viewer;
    private float lifetime;
    private int next;

    public bool Visible { get; set; } = true;

    public int Count
    {
        get
        {
            int count = 0;
            foreach (Print p in prints) if (p.renderer.enabled) count++;
            return count;
        }
    }

    public static Footprints Create(Material material, float lifetime, Transform viewer)
    {
        var made = new GameObject("Footprints").AddComponent<Footprints>();
        made.material = material;
        made.lifetime = lifetime;
        made.viewer = viewer;
        return made;
    }

    private void Awake() => block = new MaterialPropertyBlock();

    // way: where they were going. length: metres
    public void Add(RaycastHit on, Vector3 way, bool left, float length, Color color)
    {
        if (prints.Count < Most) prints.Add(Make());
        Print print = prints[next % prints.Count];
        next = (next + 1) % Most;

        // Each a little higher than the last, so overlapping ones don't flicker
        print.transform.SetPositionAndRotation(on.point + on.normal * (0.02f + 0.0002f * (next % 40)), Quaternion.LookRotation(-on.normal, Vector3.ProjectOnPlane(way, on.normal)));
        print.scale = new Vector3(left ? length * 0.5f : length * -0.5f, length, 1f);
        print.ground = on.collider;
        print.color = color;
        print.madeAt = Time.time;
        Show(print);
    }

    private Print Make()
    {
        if (quad == null) quad = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
        var g = new GameObject("Footprint");
        g.transform.SetParent(transform, false);
        g.AddComponent<MeshFilter>().sharedMesh = quad;
        var renderer = g.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.enabled = false;
        return new Print { transform = g.transform, renderer = renderer, madeAt = float.MinValue };
    }

    private void Update()
    {
        foreach (Print print in prints) Show(print);
    }

    private void Show(Print print)
    {
        float left = 1f - (Time.time - print.madeAt) / lifetime;
        bool gone = left <= 0f || print.ground == null || !print.ground.enabled || !print.ground.gameObject.activeInHierarchy;   // the floor was destroyed
        if (gone) print.madeAt = float.MinValue;
        print.renderer.enabled = !gone && Visible;
        if (!print.renderer.enabled) return;

        float bigger = Mathf.Clamp(Vector3.Distance(viewer.position, print.transform.position) / BiggerFrom, 1f, Biggest);
        print.transform.localScale = new Vector3(print.scale.x * bigger, print.scale.y * bigger, 1f);
        Color color = print.color;
        color.a *= Mathf.Min(1f, left * 1.4f);
        block.SetColor(ColorId, color);
        print.renderer.SetPropertyBlock(block);
    }
}
