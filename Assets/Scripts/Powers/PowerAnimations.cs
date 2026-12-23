using UnityEngine;

[System.Serializable]
public struct HandAnimation
{
    [Tooltip("What the player using it sees")]
    public AnimationClip firstPerson;
    [Tooltip("What everyone else sees")]
    public AnimationClip thirdPerson;
}

// The same animation for each arm. Only fill in the arms that use it.
[System.Serializable]
public struct ArmAnimations
{
    public HandAnimation left;
    public HandAnimation right;

    // hand: 0 = left, 1 = right
    public AnimationClip Get(int hand, bool firstPerson)
    {
        HandAnimation h = hand == 0 ? left : right;
        return firstPerson ? h.firstPerson : h.thirdPerson;
    }
}

// A set of arm animations that any number of powers can share. Anything left empty uses the normal animation.
[CreateAssetMenu(menuName = "Game/Power Animations")]
public class PowerAnimations : ScriptableObject
{
    [Tooltip("Played when the power fires. For charged powers, that's on release. A looping clip is held until the player stops using the power.")]
    public ArmAnimations use;
    [Tooltip("Seconds to skip at the start of the Use clips, e.g. a wind-up. The power itself always fires instantly.")]
    [Min(0f)] public float skipStart = 0f;
    [Tooltip("Other players see the arm tilt up and down with the aim. Turn off when the hand goes to a fixed place, like the ground or the mouth.")]
    public bool followAim = true;

    [Header("Only for powers with the Charge trigger")]
    [Tooltip("Plays once while charging, stretched to the charge time. Empty = the hand pulls back.")]
    public ArmAnimations charging;
    [Tooltip("Repeats while fully charged. Empty = holds the last frame of the charging clip.")]
    public ArmAnimations charged;
}
