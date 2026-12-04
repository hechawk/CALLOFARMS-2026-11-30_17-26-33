using UnityEngine;

[CreateAssetMenu(menuName = "Game/Effects/Teleport")]
public class TeleportEffect : PowerEffect
{
    public float maxDistance = 12f;
    public LayerMask obstacleMask;      // world geometry only: must NOT include the player's own layer

    public override void ServerApply(PowerContext ctx)
    {
        var movement = ctx.net.GetComponent<Movement>();
        var cc = ctx.net.GetComponent<CharacterController>();
        if (movement == null || cc == null) return;

        // Vector3 start = ctx.net.transform.position;

        // // Sweep the player's own capsule along the aim so we stop at walls instead of ending up inside them.
        // Vector3 center = start + cc.center;
        // float half = Mathf.Max(0f, cc.height * 0.5f - cc.radius);
        // Vector3 bottom = center - Vector3.up * half;
        // Vector3 top = center + Vector3.up * half;

        // float dist = maxDistance;
        // if (Physics.CapsuleCast(bottom, top, cc.radius * 0.95f, ctx.aim, out var hit,
        //                         maxDistance, obstacleMask, QueryTriggerInteraction.Ignore))
        //     dist = Mathf.Max(0f, hit.distance - 0.05f);

        // movement.ServerTeleport(start + ctx.aim * dist);
        movement.ServerTeleport(ctx.point + new Vector3(0, 2, 0));

    }
}