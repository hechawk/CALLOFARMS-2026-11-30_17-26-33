using System.Collections.Generic;
using UnityEngine;

public class ModularCharacter : MonoBehaviour
{
    [SerializeField] Transform skeletonRoot; // e.g. mixamorig:Hips
    Dictionary<string, Transform> boneMap = new();


    void Awake()
    {
        foreach (var t in skeletonRoot.GetComponentsInChildren<Transform>())
            boneMap[t.name] = t;
    }

    public GameObject AttachPart(GameObject partPrefab)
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
            smr.transform.SetParent(transform, false); // move the mesh out of the part's own armature
        }
        // Remove the part's duplicate skeleton
        foreach (var armatureRoot in part.GetComponentsInChildren<Transform>())
            if (armatureRoot.name == skeletonRoot.name && armatureRoot != skeletonRoot)
            { Destroy(armatureRoot.gameObject); break; }
        return part;
    }
}