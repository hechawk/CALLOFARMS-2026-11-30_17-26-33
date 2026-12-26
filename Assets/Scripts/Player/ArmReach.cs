using UnityEngine;

// Bends an arm so its hand ends up somewhere, for poses that no animation clip has. Call it after the animations.
public static class ArmReach
{
    // elbow: which way the elbow points. weight: 0 = leave the animation alone, 1 = all the way.
    public static void Reach(Transform hand, Vector3 target, Quaternion handRotation, Vector3 elbow, float weight)
    {
        if (weight <= 0f) return;
        Transform fore = hand.parent, upper = fore.parent;
        Quaternion upperWas = upper.rotation, foreWas = fore.rotation, handWas = hand.rotation;

        Vector3 shoulder = upper.position, way = target - shoulder;
        float a = Vector3.Distance(shoulder, fore.position), b = Vector3.Distance(fore.position, hand.position);
        float distance = Mathf.Clamp(way.magnitude, Mathf.Abs(a - b) + 0.001f, (a + b) * 0.999f);
        way.Normalize();

        float along = (a * a - b * b + distance * distance) / (2f * distance);
        Vector3 side = Vector3.ProjectOnPlane(elbow, way).normalized;
        Vector3 bend = shoulder + way * along + side * Mathf.Sqrt(Mathf.Max(0f, a * a - along * along));

        upper.rotation = Quaternion.FromToRotation(fore.position - shoulder, bend - shoulder) * upper.rotation;
        fore.rotation = Quaternion.FromToRotation(hand.position - fore.position, shoulder + way * distance - fore.position) * fore.rotation;
        if (weight >= 1f) { hand.rotation = handRotation; return; }

        Quaternion upperTo = upper.rotation, foreTo = fore.rotation;
        upper.rotation = Quaternion.Slerp(upperWas, upperTo, weight);
        fore.rotation = Quaternion.Slerp(foreWas, foreTo, weight);
        hand.rotation = Quaternion.Slerp(handWas, handRotation, weight);
    }
}
