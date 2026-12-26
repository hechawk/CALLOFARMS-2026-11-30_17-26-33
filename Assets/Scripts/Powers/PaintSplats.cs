using System.Collections.Generic;
using UnityEngine;

// The splats of paint on the map. Every client makes its own; they only have to look right. The oldest are used again.
public class PaintSplats : MonoBehaviour
{
    private const int Most = 140;
    private const float StayTime = 12f, FadeTime = 2f, PopTime = 0.1f;

    private class Splat
    {
        public Transform transform;
        public MeshRenderer renderer;
        public Collider surface;
        public Color color;
        public float size, madeAt;
    }

    private static PaintSplats instance;
    private static Mesh quad;
    private static readonly int ColorId = Shader.PropertyToID("_Color");

    private readonly List<Splat> splats = new();
    private MaterialPropertyBlock block;
    private int next;

    public static int Count
    {
        get
        {
            int count = 0;
            if (instance != null) foreach (Splat s in instance.splats) if (s.renderer.enabled) count++;
            return count;
        }
    }

    // shapes: one is picked. size: metres across.
    public static void Add(Material[] shapes, RaycastHit on, Color color, float size)
    {
        if (instance == null) instance = new GameObject("Paint Splats").AddComponent<PaintSplats>();   // gone with the scene
        instance.Put(shapes[Random.Range(0, shapes.Length)], on, color, size);
    }

    private void Awake() => block = new MaterialPropertyBlock();

    private void Put(Material shape, RaycastHit on, Color color, float size)
    {
        if (splats.Count < Most) splats.Add(Make());
        Splat splat = splats[next % splats.Count];
        next = (next + 1) % Most;

        // Each a little higher than the last, so overlapping ones don't flicker
        splat.transform.SetPositionAndRotation(on.point + on.normal * (0.012f + 0.0002f * (next % 40)),
            Quaternion.LookRotation(-on.normal, Mathf.Abs(on.normal.y) > 0.9f ? Vector3.forward : Vector3.up) * Quaternion.Euler(0f, 0f, Random.Range(0f, 360f)));
        splat.renderer.sharedMaterial = shape;
        splat.renderer.enabled = true;
        splat.surface = on.collider;
        splat.color = color;
        splat.size = size;
        splat.madeAt = Time.time;
        Show(splat);
    }

    private Splat Make()
    {
        if (quad == null) quad = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
        var g = new GameObject("Splat");
        g.transform.SetParent(transform, false);
        g.AddComponent<MeshFilter>().sharedMesh = quad;
        var renderer = g.AddComponent<MeshRenderer>();
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return new Splat { transform = g.transform, renderer = renderer };
    }

    private void Update()
    {
        foreach (Splat splat in splats)
        {
            if (!splat.renderer.enabled) continue;
            bool gone = splat.surface == null || !splat.surface.enabled || !splat.surface.gameObject.activeInHierarchy;   // the wall was destroyed
            if (gone || Time.time >= splat.madeAt + StayTime) splat.renderer.enabled = false;
            else Show(splat);
        }
    }

    private void Show(Splat splat)
    {
        float age = Time.time - splat.madeAt;
        splat.transform.localScale = Vector3.one * (splat.size * Mathf.SmoothStep(0.3f, 1f, age / PopTime));
        Color color = splat.color;
        color.a = Mathf.Clamp01((StayTime - age) / FadeTime);
        block.SetColor(ColorId, color);
        splat.renderer.SetPropertyBlock(block);
    }
}
