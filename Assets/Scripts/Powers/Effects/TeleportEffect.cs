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
        if (DuelArena.Separates(ctx.net.transform.position, ctx.point)) { ctx.cancelled = true; return; }   // no way in or out of a duel
        if (TryFindRoom(cc, ctx.point, ctx.normal, out Vector3 position)) movement.ServerTeleport(position);
        else ctx.cancelled = true;

    }

    static readonly Collider[] overlaps = new Collider[16];
    static readonly RaycastHit[] hits = new RaycastHit[16];

    // Finds where the player fits next to point, without ending up inside walls, floors or other players.
    public static bool TryFindRoom(CharacterController cc, Vector3 point, Vector3 normal, out Vector3 position)
    {
        const float gap = 0.05f;
        Transform player = cc.transform;
        float scale = player.lossyScale.y;
        float radius = cc.radius * scale;
        float half = Mathf.Max(radius, cc.height * scale * 0.5f);
        Vector3 ends = Vector3.up * (half - radius);   // from the middle of the capsule to the centre of its round ends
        position = default;

        // Move off the surface just far enough for the capsule to touch it: beside a wall, on top of a floor, under a ceiling
        Vector3 centre = point;
        if (normal != Vector3.zero)
        {
            float distance = radius + ends.y * Mathf.Abs(normal.y) + gap;
            if (Blocked(player, point + normal * 0.01f, normal, distance, out _)) return false;   // something right in front of it
            centre += normal * distance;
        }

        // Then move away from anything else too close, such as the floor below a low hit or the other wall of a corner
        for (int attempt = 0; attempt < 4; attempt++)
        {
            if (IsClear(player, centre, ends, radius))
            {
                position = centre - cc.center * scale;
                return true;
            }

            bool low = Blocked(player, centre, Vector3.down, half + gap, out float below);
            bool high = Blocked(player, centre, Vector3.up, half + gap, out float above);
            if (low && high) return false;   // not tall enough
            if (low) centre += Vector3.up * (half + gap - below);
            if (high) centre += Vector3.down * (half + gap - above);

            for (int height = -1; height <= 1; height++)
                for (int angle = 0; angle < 360; angle += 45)
                {
                    Vector3 direction = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
                    if (Blocked(player, centre + ends * height, direction, radius + gap, out float away))
                        centre -= direction * (radius + gap - away);
                }
        }
        return false;
    }

    static bool IsClear(Transform player, Vector3 centre, Vector3 ends, float radius)
    {
        int count = Physics.OverlapCapsuleNonAlloc(centre - ends, centre + ends, radius, overlaps, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (!overlaps[i].transform.IsChildOf(player)) return false;
        return true;
    }

    // Nearest thing in that direction, ignoring the player who is teleporting
    static bool Blocked(Transform player, Vector3 from, Vector3 direction, float distance, out float nearest)
    {
        nearest = distance;
        bool found = false;
        int count = Physics.RaycastNonAlloc(from, direction, hits, distance, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            if (hits[i].transform.IsChildOf(player) || hits[i].distance > nearest) continue;
            nearest = hits[i].distance;
            found = true;
        }
        return found;
    }
}
