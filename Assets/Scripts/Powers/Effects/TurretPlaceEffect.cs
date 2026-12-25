using UnityEngine;

// Puts the player's turret down in front of them. Only one at a time: call it back with a Turret Return first.
[CreateAssetMenu(menuName = "Game/Effects/Turret Place")]
public class TurretPlaceEffect : PlaceObjectEffect
{
    [Header("Shooting. Damage is at normal size, a bigger turret does more")]
    public float damage = 8f;
    public float range = 20f;
    [Tooltip("Seconds between shots")]
    public float fireInterval = 0.5f;
    [Tooltip("Seconds it needs to see someone before the first shot")]
    public float lockOnTime = 0.5f;
    [Tooltip("Degrees per second. Lower = easier to run around it.")]
    public float turnSpeed = 140f;
    [Tooltip("Degrees a shot can be off")]
    public float spread = 2.5f;

    [Header("While it's carried")]
    public float carriedInterval = 1f;
    [Tooltip("How far from where the player looks an enemy can be, in degrees")]
    public float carriedAngle = 35f;

    [Header("Itself")]
    [Tooltip("At normal size, a bigger turret has more")]
    public float health = 100f;
    [Tooltip("Seconds until there's a new one after it breaks")]
    public float rebuildTime = 15f;
    public float returnSpeed = 35f;
    [Tooltip("Room it needs, at normal size")]
    public float roomRadius = 0.4f;
    public float roomHeight = 1f;

    private static readonly Collider[] overlaps = new Collider[16];

    public override void ServerApply(PowerContext ctx)
    {
        if (!ctx.net.TryGetComponent(out PlayerTurret turret) || !turret.IsCarried) { ctx.cancelled = true; return; }

        // Always straight ahead, even when looking at the floor or the sky
        Vector3 aim = ctx.aim;
        ctx.aim = ctx.net.transform.forward;
        base.ServerApply(ctx);
        ctx.aim = aim;
        if (!ctx.cancelled) turret.ServerPlaced(ctx.net.Placed[this].GetComponent<Turret>());
    }

    protected override bool HasRoom(PowerContext ctx, Vector3 position, Quaternion rotation)
    {
        float size = ctx.net.GetComponent<PlayerTurret>().Size, radius = roomRadius * size;
        Vector3 up = rotation * Vector3.up;
        int count = Physics.OverlapCapsuleNonAlloc(position + up * radius, position + up * Mathf.Max(radius, roomHeight * size - radius), radius,
            overlaps, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (overlaps[i].GetComponentInParent<Movement>() != null) return false;
        return true;
    }
}
