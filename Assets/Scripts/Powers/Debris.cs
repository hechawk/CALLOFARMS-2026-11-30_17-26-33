using UnityEngine;

// Pieces flying off something that breaks, in its own colour. Looks only, on this client.
public static class Debris
{
    public static void Spawn(ParticleSystem prefab, Renderer broken, Color? color = null)
    {
        Bounds bounds = broken.bounds;
        ParticleSystem pieces = Object.Instantiate(prefab, bounds.center, Quaternion.identity);

        ParticleSystem.ShapeModule shape = pieces.shape;
        shape.scale = bounds.size;
        ParticleSystem.MainModule main = pieces.main;
        main.startColor = color ?? ColorOf(broken);
        pieces.Emit(Mathf.Clamp(Mathf.RoundToInt(bounds.size.x * bounds.size.y * bounds.size.z * 3f), 8, 60));
        pieces.Play();   // so it cleans itself up
    }

    // The map is coloured per vertex, buildings by their material
    private static Color ColorOf(Renderer broken)
    {
        Material material = broken.sharedMaterial;
        Color color = material != null && material.HasProperty("_BaseColor") ? material.GetColor("_BaseColor") : Color.white;
        if (broken.TryGetComponent(out MeshFilter filter) && filter.sharedMesh != null && filter.sharedMesh.isReadable)
        {
            Color[] colors = filter.sharedMesh.colors;
            if (colors.Length > 0) color *= colors[0];
        }
        color.a = 1f;
        return color;
    }
}
