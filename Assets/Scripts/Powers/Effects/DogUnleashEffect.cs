using UnityEngine;

// Lets the player's dog off its leash: it runs at enemies near it and bites them, until it's whistled back. Holds all the dog's settings too.
// Does nothing without a dog, or if it's already loose.
[CreateAssetMenu(menuName = "Game/Effects/Dog Unleash")]
public class DogUnleashEffect : PowerEffect
{
    public Dog prefab;
    [Tooltip("Seconds until there's a new dog after it's killed")]
    public float newDogTime = 12f;

    [Header("Dog, at size 1. A bigger one has more health and damage")]
    public float health = 70f;
    public float damage = 14f;
    [Tooltip("Players walk 5 and sprint 10")]
    public float speed = 9f;
    [Tooltip("When it has been whistled back, or has to catch up")]
    public float returnSpeed = 13f;
    public float turnSpeed = 600f;

    [Header("Biting")]
    [Tooltip("How far in front of it, at size 1")]
    public float biteReach = 1.1f;
    public float biteInterval = 0.8f;
    [Tooltip("Seconds from opening its mouth to the bite, to get away")]
    public float windUp = 0.2f;

    [Header("Commands")]
    [Tooltip("How far away it notices enemies")]
    public float huntRange = 30f;
    [Tooltip("How far beside its owner it walks")]
    public float heelDistance = 0.9f;
    [Tooltip("If it still isn't back after this many seconds, it appears next to its owner")]
    public float longestReturn = 6f;

    public override void ServerApply(PowerContext ctx)
    {
        if (!ctx.net.TryGetComponent(out PlayerDog dog) || !dog.ServerUnleash()) ctx.cancelled = true;
    }
}
