using UnityEngine;

// Shoots a toy soldier where the player aims. It lands, gets up and fights by itself. Holds all the soldiers' settings too.
[CreateAssetMenu(menuName = "Game/Effects/Toy Shoot")]
public class ToyShootEffect : PowerEffect
{
    public ToySoldier prefab;
    [Tooltip("How many the gun holds. That's also how many can be out at once.")]
    [Range(1, 10)] public int count = 5;
    [Tooltip("Seconds until the gun has a new one for each that broke")]
    public float refillTime = 4f;

    [Header("Flying")]
    public float shootSpeed = 22f;
    public float gravity = 20f;
    [Tooltip("Seconds from landing to getting up")]
    public float getUpTime = 0.6f;

    [Header("Soldier, at normal size. A bigger one has more health and damage")]
    public float health = 8f;
    public float speed = 5f;
    public float turnSpeed = 540f;
    [Tooltip("Rays grow it up to this many times its size: at 4.4 it's as big as a player")]
    [Min(1.1f)] public float grownScale = 4.4f;

    [Header("Its gun, at normal size")]
    public float damage = 3f;
    public float fireInterval = 0.8f;
    [Tooltip("Degrees")]
    public float spread = 3f;
    [Tooltip("Seconds it aims before the first shot")]
    public float aimTime = 0.4f;
    [Tooltip("It stops to shoot somewhere between these distances, so they don't all stand together")]
    public float minRange = 7f;
    public float maxRange = 12f;

    [Header("Behaviour")]
    [Tooltip("How far away it notices enemies")]
    public float huntRange = 30f;
    [Tooltip("How close to its owner it stays when there's nobody to fight")]
    public float followDistance = 2f;
    [Tooltip("Called back, it flies the rest of the way after this many seconds")]
    public float walkBackTime = 5f;

    public override void ServerApply(PowerContext ctx)
    {
        if (!ctx.net.TryGetComponent(out PlayerToys toys) || !toys.ServerShoot(ctx)) ctx.cancelled = true;
    }
}
