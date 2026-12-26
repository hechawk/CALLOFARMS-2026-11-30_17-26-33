using UnityEngine;

// Stabs with the hand that pulls the string, which lets go of it. Put a Ray Target and a Damage after it.
// The arm plays the animation of the power on left click, so the stab is set there.
[CreateAssetMenu(menuName = "Game/Effects/Bow Dagger")]
public class BowDaggerEffect : PowerEffect
{
    public const int ArmSlot = 2;   // the right hand's first power

    [Tooltip("Seconds until the string can be pulled again")]
    public float busyTime = 0.5f;

    public override void ServerApply(PowerContext ctx)
    {
        ctx.net.GetComponent<PlayerBow>().ServerInterrupt(busyTime);
        ctx.animateSlot = ArmSlot;
    }
}
