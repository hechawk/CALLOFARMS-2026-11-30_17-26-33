using UnityEngine;

// Puts down a dino egg, which grows until the power is used again: then a dino as big as the egg comes out.
// While there's a dino it does nothing. Holds all the dino's settings too.
[CreateAssetMenu(menuName = "Game/Effects/Dino Egg")]
public class DinoEggEffect : PlaceObjectEffect
{
    [Header("Egg")]
    [Tooltip("For a player of normal size, a bigger player lays a bigger egg")]
    public float startSize = 0.4f;
    [Tooltip("It stops growing by itself here")]
    public float fullSize = 2f;
    [Tooltip("Seconds from the start size to the full size")]
    public float growTime = 40f;
    [Tooltip("At size 1")]
    public float eggHealth = 60f;

    [Header("Dino, at size 1. A bigger one has more health and damage")]
    public float health = 120f;
    public float damage = 20f;
    public float speed = 7f;
    public float turnSpeed = 420f;

    [Header("Biting")]
    [Tooltip("How far in front of it, at size 1")]
    public float biteReach = 1.3f;
    public float biteInterval = 1f;
    [Tooltip("Seconds from opening its mouth to the bite, to get away")]
    public float windUp = 0.3f;

    [Header("Commands")]
    [Tooltip("How far away it notices enemies")]
    public float huntRange = 25f;
    [Tooltip("How close to its owner it stays")]
    public float followDistance = 2.5f;

    [Tooltip("Seconds until there's a new egg after the egg or dino is killed")]
    public float newEggTime = 12f;

    public override void ServerApply(PowerContext ctx)
    {
        if (!ctx.net.TryGetComponent(out PlayerDino dino)) { ctx.cancelled = true; return; }
        if (dino.ServerHatch()) return;
        if (!dino.HasEgg) { ctx.cancelled = true; return; }

        // Always straight ahead, even when looking at the floor or the sky
        Vector3 aim = ctx.aim;
        ctx.aim = ctx.net.transform.forward;
        base.ServerApply(ctx);
        ctx.aim = aim;
        if (!ctx.cancelled) dino.ServerPlaced(ctx.net.Placed[this].GetComponent<Dino>(), startSize * ctx.UserSize);
    }
}
