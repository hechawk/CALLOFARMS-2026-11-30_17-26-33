using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Copies of everything a player is made of, in a see-through material. Not on the player, or a disguise would copy them too.
public class SeeThroughCopy
{
    private readonly GameObject root = new("See-through copy");
    private readonly List<(Transform copy, Transform original)> follow = new();

    public SeeThroughCopy(GameObject player, Material material)
    {
        int viewmodel = LayerMask.NameToLayer("Viewmodel");
        foreach (Renderer original in player.GetComponentsInChildren<Renderer>())
        {
            if (original.gameObject.layer == viewmodel) continue;
            if (original.TryGetComponent(out TMPro.TMP_Text _)) continue;
            var copy = new GameObject(original.name);
            copy.transform.SetParent(root.transform, false);

            Renderer shown;
            Mesh mesh;
            if (original is SkinnedMeshRenderer skin)
            {
                var s = copy.AddComponent<SkinnedMeshRenderer>();
                s.sharedMesh = mesh = skin.sharedMesh;
                s.bones = skin.bones;
                s.rootBone = skin.rootBone;
                s.updateWhenOffscreen = true;
                shown = s;
            }
            else if (original is MeshRenderer && original.TryGetComponent(out MeshFilter filter))
            {
                copy.AddComponent<MeshFilter>().sharedMesh = mesh = filter.sharedMesh;
                shown = copy.AddComponent<MeshRenderer>();
            }
            else { Object.Destroy(copy); continue; }

            var materials = new Material[mesh != null ? mesh.subMeshCount : 1];
            System.Array.Fill(materials, material);
            shown.sharedMaterials = materials;
            shown.shadowCastingMode = ShadowCastingMode.Off;
            shown.receiveShadows = false;
            follow.Add((copy.transform, original.transform));
        }
    }

    // Every frame, after the animations
    public void Follow()
    {
        foreach (var (copy, original) in follow)
        {
            bool there = original != null && original.gameObject.activeInHierarchy;   // a gun can be put away
            if (copy.gameObject.activeSelf != there) copy.gameObject.SetActive(there);
            if (!there) continue;
            copy.SetPositionAndRotation(original.position, original.rotation);
            copy.localScale = original.lossyScale;
        }
    }

    public void Destroy()
    {
        if (root != null) Object.Destroy(root);
    }
}
