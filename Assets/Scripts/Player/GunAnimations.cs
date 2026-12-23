using UnityEngine;

// How the arms hold and use one kind of gun. Goes on the gun prefab. Anything left empty uses the pistol's clip.
// The gun's own moving parts (slide, magazine) are separate, on the gun prefab's animator.
[CreateAssetMenu(menuName = "Game/Gun Animations")]
public class GunAnimations : ScriptableObject
{
    [Header("Holding it (these loop)")]
    public ArmAnimations idle;
    [Tooltip("Empty = the idle clip above, if there is one")]
    public ArmAnimations walk;
    [Tooltip("Empty = the walk clip above, if there is one")]
    public ArmAnimations run;
    public ArmAnimations aim;

    [Header("Using it (these play once)")]
    [Tooltip("From the hip. A Use clip in the power's own animations replaces this.")]
    public ArmAnimations fire;
    public ArmAnimations aimFire;
    [Tooltip("Pulling the trigger with no ammo, if auto reload is off")]
    public ArmAnimations empty;
    [Tooltip("Stretched to the power's reload time")]
    public ArmAnimations reload;
    public ArmAnimations draw;

    // Every clip in a fixed order, so two sets can be matched up. Null where there isn't one.
    public AnimationClip[] Clips(int hand, bool firstPerson)
    {
        AnimationClip idleClip = idle.Get(hand, firstPerson);
        AnimationClip walkClip = Or(walk.Get(hand, firstPerson), idleClip);
        return new[]
        {
            idleClip,
            walkClip,
            Or(run.Get(hand, firstPerson), walkClip),
            aim.Get(hand, firstPerson),
            fire.Get(hand, firstPerson),
            aimFire.Get(hand, firstPerson),
            empty.Get(hand, firstPerson),
            reload.Get(hand, firstPerson),
            draw.Get(hand, firstPerson)
        };
    }

    private static AnimationClip Or(AnimationClip clip, AnimationClip fallback) => clip != null ? clip : fallback;
}
