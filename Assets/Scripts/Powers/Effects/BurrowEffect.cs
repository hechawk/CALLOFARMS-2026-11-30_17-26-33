using UnityEngine;

// Go underground for as long as the button is held, then burst out and throw everyone nearby back.
// Use it on a power with the Press trigger. The cooldown starts on the way out.
[CreateAssetMenu(menuName = "Game/Effects/Burrow")]
public class BurrowEffect : PowerEffect
{
    [Tooltip("Longest time underground, in seconds")]
    public float maxTime = 5f;

    [Header("Bursting out")]
    public float knockRadius = 3f;
    [Tooltip("How fast people are thrown away, and up")]
    public float knockBack = 9f;
    public float knockUp = 5f;
    [Tooltip("The player's own hop")]
    public float hop = 6f;

    public override void ServerApply(PowerContext ctx)
    {
        var burrow = ctx.net.GetComponent<PlayerBurrow>();
        if (burrow == null || !burrow.ServerStart(this, ctx.slot)) { ctx.cancelled = true; return; }
        ctx.cooldownLater = true;
    }
}
