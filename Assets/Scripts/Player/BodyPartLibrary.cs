using System;
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Game/Body Part Library")]
public class BodyPartLibrary : ScriptableObject
{
    public BodyPart[] parts;

    public BodyPart Get(int index) =>
        (index >= 0 && index < parts.Length) ? parts[index] : null; // bad indexes just give no part

    public int IndexOf(BodyPart part) => part == null ? -1 : Array.IndexOf(parts, part);

    // Fills every empty (or wrong type) slot with a random part of the right type
    public Loadout FillMissing(Loadout l)
    {
        // Never submitted: its zeros are not real choices
        if (!l.isSet) l.head = l.body = l.leftArm = l.rightArm = l.legs = -1;

        l.head = ValidOrRandom(l.head, BodyComponent.Head);
        l.body = ValidOrRandom(l.body, BodyComponent.Body);
        l.leftArm = ValidOrRandom(l.leftArm, BodyComponent.LeftArm);
        l.rightArm = ValidOrRandom(l.rightArm, BodyComponent.RightArm);
        l.legs = ValidOrRandom(l.legs, BodyComponent.Legs);
        l.isSet = true;
        return l;
    }

    int ValidOrRandom(int index, BodyComponent type)
    {
        var current = Get(index);
        if (current != null && current.bodyComponent == type) return index;

        var options = new List<int>();
        for (int i = 0; i < parts.Length; i++)
            if (parts[i] != null && parts[i].bodyComponent == type) options.Add(i);

        return options.Count > 0 ? options[UnityEngine.Random.Range(0, options.Count)] : -1;
    }
}