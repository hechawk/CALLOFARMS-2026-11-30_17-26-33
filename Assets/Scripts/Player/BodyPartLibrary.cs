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
        FillArms(ref l);
        l.legs = ValidOrRandom(l.legs, BodyComponent.Legs);
        l.isSet = true;
        return l;
    }

    bool IsTwoHanded(int index) => Get(index) is { IsArm: true, twoHanded: true };

    void FillArms(ref Loadout l)
    {
        // Nothing chosen: any arm, so also a two-handed one
        if (Get(l.leftArm) == null && Get(l.rightArm) == null) l.leftArm = ValidOrRandom(-1, BodyComponent.LeftArm, -1, true);

        if (IsTwoHanded(l.leftArm)) { l.rightArm = l.leftArm; return; }
        if (IsTwoHanded(l.rightArm)) { l.leftArm = l.rightArm; return; }

        if (l.rightArm == l.leftArm) l.rightArm = -1;   // the same arm can't be on both sides
        l.leftArm = ValidOrRandom(l.leftArm, BodyComponent.LeftArm, l.rightArm);
        l.rightArm = ValidOrRandom(l.rightArm, BodyComponent.RightArm, l.leftArm);
    }

    // except: never picked at random
    int ValidOrRandom(int index, BodyComponent slot, int except = -1, bool twoHanded = false)
    {
        var current = Get(index);
        if (current != null && current.Fits(slot)) return index;

        var options = new List<int>();
        for (int i = 0; i < parts.Length; i++)
            if (i != except && parts[i] != null && parts[i].Fits(slot) && (twoHanded || !IsTwoHanded(i))) options.Add(i);

        return options.Count > 0 ? options[UnityEngine.Random.Range(0, options.Count)] : -1;
    }
}