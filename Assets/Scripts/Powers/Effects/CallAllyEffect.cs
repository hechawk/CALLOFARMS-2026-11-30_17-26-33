using UnityEngine;

// Brings an ally to the user: the one from a Make Ally, otherwise the teammate nearest to where they look
[CreateAssetMenu(menuName = "Game/Effects/Call Ally")]
public class CallAllyEffect : PowerEffect
{
    [Tooltip("For a player of normal size, a bigger one reaches further")]
    public float range = 40f;

    private static readonly float[] Sides = { 0f, 45f, -45f, 90f, -90f, 135f, -135f, 180f };

    public override void ServerApply(PowerContext ctx)
    {
        PlayerTeam ally = ctx.net.GetComponent<PlayerTeam>().FindCallable(range * ctx.UserSize, ctx.aim);
        if (ally == null || !TryFindSpot(ctx, ally, out Vector3 spot)) { ctx.cancelled = true; return; }

        Vector3 from = ally.transform.position;
        ally.GetComponent<Movement>().ServerTeleport(spot);
        ctx.net.GetComponent<PlayerTeam>().ServerShowCalled(from, spot);
    }

    // Next to the user, in front if there's room, and never on the other side of a wall
    private static bool TryFindSpot(PowerContext ctx, PlayerTeam ally, out Vector3 spot)
    {
        Transform user = ctx.net.transform;
        float feet = ctx.net.GetComponent<Movement>().FeetBelow * user.lossyScale.y;
        var movement = ally.GetComponent<Movement>();
        float middle = movement.FeetBelow * ally.transform.lossyScale.y + 0.05f;
        float distance = 0.9f * (user.lossyScale.x + ally.transform.lossyScale.x);
        int scenery = ~((1 << ctx.net.gameObject.layer) | (1 << 2));
        foreach (float side in Sides)
        {
            Vector3 to = user.position + Quaternion.Euler(0f, user.eulerAngles.y + side, 0f) * Vector3.forward * distance;
            if (Physics.Linecast(user.position, to, scenery, QueryTriggerInteraction.Ignore)) continue;
            to.y += middle - feet;
            if (TeleportEffect.TryFindRoom(ally.GetComponent<CharacterController>(), to, Vector3.zero, out spot)) return true;
        }
        spot = default;
        return false;
    }
}
