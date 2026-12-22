using System;
using UnityEngine;

[CreateAssetMenu(menuName = "Game/Body Part Library")]
public class BodyPartLibrary : ScriptableObject
{
    public BodyPart[] parts;

    public BodyPart Get(int index) =>
        (index >= 0 && index < parts.Length) ? parts[index] : null; // bad indexes just give no part

    public int IndexOf(BodyPart part) => part == null ? -1 : Array.IndexOf(parts, part);
}