using UnityEngine;

// Raises the dead body the player looks at as a zombie that fights for them. Holds all the zombies' settings too.
// Does nothing without a body, or with enough zombies already.
[CreateAssetMenu(menuName = "Game/Effects/Zombie Raise")]
public class ZombieRaiseEffect : PowerEffect
{
    public Zombie prefab;
    [Tooltip("How far away a body can be")]
    public float range = 12f;
    [Tooltip("Zombies at the same time")]
    [Min(1)] public int most = 3;
    [Tooltip("Seconds a body lies there")]
    public float bodyTime = 30f;

    [Header("Zombie, at size 1. A bigger one has more health and damage")]
    public float health = 80f;
    public float damage = 18f;
    [Tooltip("Players walk 5 and sprint 10")]
    public float speed = 4.5f;
    public float turnSpeed = 320f;

    [Header("Attacking")]
    [Tooltip("How far in front of it, at size 1")]
    public float reach = 1.2f;
    public float biteInterval = 1.3f;
    [Tooltip("Seconds from lifting its arms to the hit, to get away")]
    public float windUp = 0.45f;
    [Tooltip("How far away it notices enemies")]
    public float huntRange = 25f;
    [Tooltip("How close it stays to its owner when there's nobody to attack")]
    public float followDistance = 2.5f;

    public override void ServerApply(PowerContext ctx)
    {
        if (!ctx.net.TryGetComponent(out PlayerZombies zombies) || !zombies.ServerRaise(this, ctx.origin, ctx.aim)) ctx.cancelled = true;
    }
}
