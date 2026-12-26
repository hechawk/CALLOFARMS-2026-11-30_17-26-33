using UnityEngine;

// Takes the user to the other side of the wall they aim at. Without enough room there, nothing happens and it costs nothing.
[CreateAssetMenu(menuName = "Game/Effects/Pass Wall")]
public class PassWallEffect : PowerEffect
{
    [Header("For a player of normal size")]
    [Tooltip("How far away the wall can be")]
    public float reach = 3f;
    [Tooltip("How thick it can be")]
    public float thickness = 4f;
    [Tooltip("How far below the ground on the other side can be")]
    public float maxDrop = 6f;

    private const float Step = 0.2f;

    public override void ServerApply(PowerContext ctx)
    {
        if (!TryFind(ctx.net.GetComponent<Movement>(), ctx.origin, ctx.aim, out Vector3 position)) { ctx.cancelled = true; return; }
        ctx.net.GetComponent<PlayerWarp>().ServerWarpTo(position);
    }

    // Also works on clients, for the hint on the HUD
    public bool TryFind(Movement player, Vector3 eyes, Vector3 aim, out Vector3 position)
    {
        position = default;
        float size = player.transform.lossyScale.y;
        if (!PlaceObjectEffect.TryHit(eyes, aim, reach * size, out RaycastHit wall) || Mathf.Abs(wall.normal.y) > 0.7f) return false;   // a floor or ceiling

        // Where they look, otherwise the shortest way: looking along a wall makes it very thick
        return TryBehind(player, wall.point, aim, size, out position) || TryBehind(player, wall.point, -wall.normal, size, out position);
    }

    private bool TryBehind(Movement player, Vector3 wall, Vector3 way, float size, out Vector3 position)
    {
        position = default;
        way = Vector3.ProjectOnPlane(way, Vector3.up).normalized;
        if (way == Vector3.zero) return false;

        Vector3 from = player.transform.position;
        float radius = player.FullRadius * size;
        for (float through = 0f; through <= thickness * size; through += Step)
        {
            Vector3 at = wall + way * (through + radius);
            at.y = from.y;
            if (!player.CanStandAt(at, out position))
            {
                // Lower ground behind it, or they jumped
                if (!PlaceObjectEffect.TryHit(at, Vector3.down, maxDrop * size, out RaycastHit ground)) continue;
                if (!player.CanStandAt(ground.point + Vector3.up * (player.FeetBelow * size), out position)) continue;
            }
            if (!DuelArena.Separates(from, position) && !IsTaken(player, position, size)) return true;
        }
        return false;
    }

    // By another player
    private static bool IsTaken(Movement player, Vector3 position, float size)
    {
        float radius = player.FullRadius * size;
        Vector3 half = Vector3.up * Mathf.Max(0f, player.FullHeight * 0.5f * size - radius);
        return Physics.CheckCapsule(position - half, position + half, radius, 1 << player.gameObject.layer, QueryTriggerInteraction.Ignore);
    }
}
