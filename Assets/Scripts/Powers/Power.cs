using UnityEngine;

// Press = once per click, Hold = repeats while held, Charge = hold to charge, fires on release
public enum TriggerMode : byte { Press, Hold, Charge }

[CreateAssetMenu(menuName = "Game/Power")]
public class Power : ScriptableObject
{
    [Header("Use")]
    public TriggerMode trigger = TriggerMode.Press;
    public float cooldown = 0.5f;
    public int cost = 0;              // ammo or mana per use, 0 = free

    [Header("Charge (only for the Charge trigger)")]
    [Tooltip("Seconds of holding to reach full charge. It then waits until the button is released.")]
    [Min(0.05f)] public float chargeTime = 1f;
    [Tooltip("Releasing before this much charge cancels for free. 0 = any tap fires.")]
    [Range(0f, 1f)] public float minCharge = 0f;

    [Header("Ammo")]
    public bool usesAmmo;
    public int magazineSize = 30;
    public float reloadTime = 1.5f;

    [Header("Behaviour")]
    public PowerEffect[] effects;     // run in order, e.g. RayTarget then DamageEffect

    [Header("Looks")]
    [Tooltip("Optional ray drawn from the hand to wherever the power hit")]
    public PowerBeam beamPrefab;
    [Tooltip("Optional other ray for when it helps someone, e.g. healing an ally")]
    public PowerBeam friendlyBeamPrefab;
    [Tooltip("Optional gun held in the hand. Uses the gun animations instead of the cast.")]
    public GunView gunPrefab;
    [Tooltip("Shown when it can be picked up, for guns that a Gun-Gun shoots")]
    public string gunName;

    [Tooltip("For throwing the arm's held item: it disappears from the hand and comes back when the cooldown ends.")]
    public bool itemLeavesHand;

    [Tooltip("Optional arm animations, which several powers can share. Empty = the normal cast or gun shot.")]
    public PowerAnimations animations;

    // hand: 0 = left, 1 = right. Null means use the normal animation.
    public AnimationClip UseAnimation(int hand, bool firstPerson) => animations != null ? animations.use.Get(hand, firstPerson) : null;
    public AnimationClip ChargingAnimation(int hand, bool firstPerson) => animations != null ? animations.charging.Get(hand, firstPerson) : null;
    public AnimationClip ChargedAnimation(int hand, bool firstPerson) => animations != null ? animations.charged.Get(hand, firstPerson) : null;
    public float AnimationStart => animations != null ? animations.skipStart : 0f;

    // Server only. The controller calls this once it decides the power fires.
    public void ServerUse(PowerContext ctx)
    {
        foreach (var e in effects)
        {
            e.ServerApply(ctx);
            if (ctx.cancelled) return;
        }
    }
}