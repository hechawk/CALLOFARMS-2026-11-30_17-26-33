using System.Collections.Generic;
using UnityEngine;

public class ModularCharacter : MonoBehaviour
{
    [SerializeField] Transform skeletonRoot; // e.g. mixamorig:Hips
    Dictionary<string, Transform> boneMap = new();
    readonly Dictionary<BodyComponent, GameObject> attached = new();


    void Awake()
    {
        foreach (var t in skeletonRoot.GetComponentsInChildren<Transform>())
            boneMap[t.name] = t;
    }

    // Puts a part in its slot, removing whatever was there before
    public void SetPart(BodyPart part)
    {
        if (part == null || part.viewPrefab == null) return;

        if (attached.TryGetValue(part.bodyComponent, out var old) && old != null) Destroy(old);
        attached[part.bodyComponent] = AttachPart(part.viewPrefab);
    }

    GameObject AttachPart(GameObject partPrefab)
    {
        var part = Instantiate(partPrefab, transform);
        foreach (var smr in part.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            var oldBones = smr.bones;
            var newBones = new Transform[oldBones.Length];
            for (int i = 0; i < oldBones.Length; i++)
                newBones[i] = boneMap[oldBones[i].name];

            smr.bones = newBones;
            smr.rootBone = boneMap[smr.rootBone.name];
            // Move the mesh out of the part's own armature, but keep it under the part so both are removed together
            if (smr.transform != part.transform) smr.transform.SetParent(part.transform, false);
        }
        // Remove the part's duplicate skeleton
        foreach (var armatureRoot in part.GetComponentsInChildren<Transform>())
            if (armatureRoot.name == skeletonRoot.name && armatureRoot != skeletonRoot)
            { Destroy(armatureRoot.gameObject); break; }
        return part;
    }
}