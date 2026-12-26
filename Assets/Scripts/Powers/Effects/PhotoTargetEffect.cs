using UnityEngine;

// Targets every player in a selfie: the camera is held out in front, looking back past the player.
// Put a Damage after it. The phone's screen uses the same numbers, so what you see is what gets hit.
[CreateAssetMenu(menuName = "Game/Effects/Photo Target")]
public class PhotoTargetEffect : PowerEffect
{
    [Tooltip("How far in front of the eyes the phone is")]
    public float armLength = 0.9f;
    [Tooltip("How far behind the phone players still count")]
    public float range = 30f;
    [Range(10f, 120f)] public float verticalFov = 45f;
    [Tooltip("Width of the picture divided by its height")]
    public float aspect = 2f;

    private const float WallGap = 0.1f;
    private static readonly RaycastHit[] hits = new RaycastHit[16];

    // Where the phone's camera is for a player looking this way
    public void GetCamera(Vector3 eye, Vector3 aim, out Vector3 position, out Quaternion rotation)
    {
        float distance = armLength;
        if (FirstScenery(eye, aim, armLength + WallGap, out float wall)) distance = Mathf.Max(0f, wall - WallGap);
        position = eye + aim * distance;
        rotation = Quaternion.LookRotation(-aim);
    }

    public override void ServerApply(PowerContext ctx)
    {
        ctx.targets.Clear();
        GetCamera(ctx.origin, ctx.aim, out Vector3 camera, out Quaternion rotation);
        ctx.point = camera;
        ctx.normal = Vector3.zero;

        foreach (Health player in FindObjectsByType<Health>())
        {
            if (player.gameObject == ctx.net.gameObject || player.IsDead || PlayerTeam.Allied(player, ctx.net)) continue;
            if (IsInPhoto(player, camera, rotation)) ctx.targets.Add(player.gameObject);
        }
    }

    // Seeing the head, the middle or the feet is enough
    private bool IsInPhoto(Health player, Vector3 camera, Quaternion rotation)
    {
        if (!player.TryGetComponent(out Collider body)) return false;
        Bounds b = body.bounds;
        for (int i = -1; i <= 1; i++)
        {
            Vector3 point = b.center + Vector3.up * (b.extents.y * 0.8f * i);
            Vector3 local = Quaternion.Inverse(rotation) * (point - camera);
            if (local.z <= 0f || local.z > range) continue;

            float halfHeight = Mathf.Tan(verticalFov * 0.5f * Mathf.Deg2Rad) * local.z;
            if (Mathf.Abs(local.y) > halfHeight || Mathf.Abs(local.x) > halfHeight * aspect) continue;

            Vector3 to = point - camera;
            if (!FirstScenery(camera, to.normalized, to.magnitude, out _)) return true;
        }
        return false;
    }

    // Players and projectiles don't block the view
    private static bool FirstScenery(Vector3 from, Vector3 direction, float distance, out float nearest)
    {
        nearest = distance;
        bool found = false;
        int count = Physics.RaycastNonAlloc(from, direction, hits, distance, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Collider c = hits[i].collider;
            if (hits[i].distance > nearest || c.GetComponentInParent<Health>() != null || c.GetComponentInParent<Projectile>() != null) continue;
            nearest = hits[i].distance;
            found = true;
        }
        return found;
    }
}
