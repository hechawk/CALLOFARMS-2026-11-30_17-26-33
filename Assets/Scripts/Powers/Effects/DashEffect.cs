using UnityEngine;

[CreateAssetMenu(menuName = "Game/Effects/Dash")]
public class DashEffect : PowerEffect
{
    public float speed = 30f;
    public float duration = 0.15f;
    public bool horizontalOnly = true;
    public bool dashToPoint = false; // if true needs a raycast before

    Vector3 dir;

    public override void ServerApply(PowerContext ctx)
    {
        var movement = ctx.net.GetComponent<Movement>();

        if (dashToPoint) {
            float distance = Vector3.Distance(ctx.net.transform.position, ctx.point);
            dir = (ctx.point - ctx.net.transform.position).normalized;
            if (horizontalOnly) dir.y = 0f;
            if (dir.sqrMagnitude < 0.0001f) return;
            Vector3 velocity = dir * speed;
            duration = distance / speed;
            movement.ServerStartDash(velocity, duration);
        } else {
            if (movement == null) return;
            dir = ctx.aim;
            if (horizontalOnly) dir.y = 0f;
            if (dir.sqrMagnitude < 0.0001f) return;

            movement.ServerStartDash(dir.normalized * speed, duration);
        }
    }
}