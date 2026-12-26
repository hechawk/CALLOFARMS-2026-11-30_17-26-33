using UnityEngine;

// Heals the user over time, until they get hurt. Free when they have all their health.
[CreateAssetMenu(menuName = "Game/Effects/Heal Self")]
public class HealSelfEffect : PowerEffect
{
    [Tooltip("Health in total, for a player of normal size. Bigger players have more health and get more back.")]
    public float amount = 40f;
    [Tooltip("Seconds it takes")]
    public float seconds = 2f;

    public override void ServerApply(PowerContext ctx)
    {
        if (!ctx.net.GetComponent<PlayerHealer>().ServerHealSelf(amount, seconds)) ctx.cancelled = true;
    }
}
