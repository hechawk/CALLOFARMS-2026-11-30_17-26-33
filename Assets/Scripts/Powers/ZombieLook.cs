using System.Collections.Generic;
using UnityEngine;

// The rotten green colour of zombies, for raised bodies and for players who came back as one. Looks only, on this client.
public static class ZombieLook
{
    private static readonly Color Rotten = new(0.42f, 0.72f, 0.3f);
    private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

    public static void Tint(IEnumerable<GameObject> parts, bool on)
    {
        var block = new MaterialPropertyBlock();
        foreach (GameObject part in parts)
            foreach (Renderer r in part.GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = r.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    if (!on) { r.SetPropertyBlock(null, i); continue; }
                    if (materials[i] == null || !materials[i].HasProperty(BaseColor)) continue;

                    // Towards green, but still a bit like they were
                    Color was = materials[i].GetColor(BaseColor), now = Color.Lerp(was * Rotten, Rotten * Mathf.Lerp(0.35f, 0.9f, was.grayscale), 0.55f);
                    now.a = was.a;
                    block.SetColor(BaseColor, now);
                    r.SetPropertyBlock(block, i);
                }
            }
    }
}
