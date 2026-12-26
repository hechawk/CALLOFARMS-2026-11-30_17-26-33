using UnityEngine;

// Paint in every direction, for a thrown can that lands. Walls and shields stop it, and allies are left alone.
[CreateAssetMenu(menuName = "Game/Effects/Paint Burst")]
public class PaintBurstEffect : PowerEffect
{
    [Tooltip("For a can of normal size")]
    public float radius = 5f;
    [Tooltip("Part of the screen it covers. The most is 0.7.")]
    [Range(0f, 0.7f)] public float amount = 0.5f;

    public override void ServerApply(PowerContext ctx)
    {
        if (ctx.net == null) return;   // they left
        var painter = ctx.net.GetComponent<PlayerPaint>();
        float reach = radius * ctx.size;
        Vector3 centre = ctx.point + ctx.normal * 0.05f;   // just off the wall it hit
        bool any = false;
        foreach (Movement player in FindObjectsByType<Movement>())
        {
            if (player.gameObject == ctx.net.gameObject || !player.TryGetComponent(out CharacterController body)) continue;
            if (Vector3.Distance(centre, body.ClosestPoint(centre)) > reach || !ExplosionEffect.IsExposed(centre, body, player.transform)) continue;
            any |= player.GetComponent<PlayerPaint>().ServerPaint(painter, amount, ctx.point);
        }
        if (any) ctx.net.BroadcastEvent(PlayerEvent.Hit, ctx.point);
        painter.ServerShowBurst(centre, reach);
    }
}
