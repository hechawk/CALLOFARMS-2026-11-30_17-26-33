using UnityEngine;

// Sends the player's hawk to where they look. It circles there and marks every enemy it can see. Using it again calls it back.
// Holds all the hawk's settings too.
[CreateAssetMenu(menuName = "Game/Effects/Hawk Spot")]
public class HawkSpotEffect : PowerEffect
{
    public Hawk prefab;
    [Tooltip("How far away it can be sent")]
    public float reach = 40f;
    [Tooltip("Seconds it stays out before it comes back by itself")]
    public float flightTime = 20f;
    [Tooltip("Seconds it has to rest when it's back")]
    public float restTime = 6f;
    [Tooltip("Seconds until there's a new hawk after it's killed")]
    public float newHawkTime = 15f;
    [Tooltip("At size 1")]
    public float health = 40f;

    [Header("Flying, in metres and seconds")]
    public float speed = 13f;
    [Tooltip("Degrees per second. Lower = wider turns, and easier to dodge")]
    public float turnSpeed = 200f;
    [Tooltip("How high above the ground it circles, if there's no ceiling")]
    public float height = 11f;
    public float circleRadius = 7f;

    [Header("Spotting")]
    public float spotRange = 28f;
    [Tooltip("Seconds an enemy stays marked after it last saw them")]
    public float markedFor = 2.5f;

    [Header("Attacking")]
    [Tooltip("At size 1")]
    public float damage = 24f;
    public float diveSpeed = 24f;
    [Tooltip("How far away it goes after enemies")]
    public float attackRange = 40f;
    [Tooltip("How close its claws have to get, at size 1")]
    public float clawReach = 0.8f;

    public override void ServerApply(PowerContext ctx)
    {
        if (!ctx.net.TryGetComponent(out PlayerHawk hawk) || !hawk.ServerSend(ctx)) ctx.cancelled = true;
    }
}
