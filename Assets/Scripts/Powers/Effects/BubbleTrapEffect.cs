using UnityEngine;

// Shoots a bubble that traps the first enemy it touches. Use it on a power with the Charge trigger: more charge = bigger and slower.
[CreateAssetMenu(menuName = "Game/Effects/Bubble Trap")]
public class BubbleTrapEffect : PowerEffect
{
    public Bubble prefab;

    [Header("Without charge, and fully charged")]
    public float smallRadius = 0.45f;
    public float bigRadius = 1.2f;
    public float smallSpeed = 16f;
    public float bigSpeed = 9f;

    [Tooltip("Seconds it flies before it pops by itself")]
    public float flyTime = 3f;

    [Header("With someone inside")]
    public float trapTime = 4f;
    [Tooltip("How fast it carries them up")]
    public float riseSpeed = 1.2f;

    public override void ServerApply(PowerContext ctx) =>
        Instantiate(prefab, ctx.origin, Quaternion.identity).ServerLaunch(this, ctx);
}
