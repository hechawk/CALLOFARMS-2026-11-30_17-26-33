using UnityEngine;

// Makes a copy of the player that runs around and attacks enemies. It shoots if they have a gun, otherwise it punches. A new one replaces the last.
[CreateAssetMenu(menuName = "Game/Effects/Clone Self")]
public class CloneSelfEffect : PowerEffect
{
    public PlayerClone prefab;
    [Tooltip("Seconds")]
    public float lifetime = 25f;

    [Header("At normal size. A bigger one has more health and damage")]
    public float health = 60f;

    [Header("With a gun")]
    public float shotDamage = 8f;
    public float shotInterval = 0.45f;
    public float range = 22f;
    [Tooltip("Seconds it needs to see someone before the first shot")]
    public float aimTime = 0.5f;
    [Tooltip("Degrees a shot can be off")]
    public float spread = 3f;

    [Header("Without one")]
    public float punchDamage = 15f;
    public float punchInterval = 0.8f;

    [Header("Moving")]
    [Tooltip("How far away it notices enemies")]
    public float huntRange = 30f;
    [Tooltip("How far from its owner it goes when there's nobody to attack")]
    public float wanderDistance = 7f;

    public override void ServerApply(PowerContext ctx)
    {
        if (!ctx.net.TryGetComponent(out PlayerCloner cloner) || !cloner.ServerCloneSelf(this)) ctx.cancelled = true;
    }
}
