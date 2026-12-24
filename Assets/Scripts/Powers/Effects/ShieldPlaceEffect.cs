using UnityEngine;

// Plants the shield in front of the player as cover. Using it again takes it back, from anywhere.
[CreateAssetMenu(menuName = "Game/Effects/Shield Place")]
public class ShieldPlaceEffect : PlaceObjectEffect
{
    [Tooltip("Damage a planted shield can take at full strength")]
    public float placedStrength = 150f;
    [Tooltip("Half the size of the space it needs, and where the middle of that is")]
    public Vector3 roomHalfSize = new Vector3(0.5f, 0.65f, 0.12f);
    public Vector3 roomCentre = new Vector3(0f, 0.75f, 0f);

    private static readonly Collider[] overlaps = new Collider[16];

    public override void ServerApply(PowerContext ctx)
    {
        if (!ctx.net.TryGetComponent(out PlayerShield shield)) { ctx.cancelled = true; return; }
        if (shield.ServerTakeBack()) return;
        if (!shield.IsReady) { ctx.cancelled = true; return; }

        // Always straight ahead, even when looking at the floor or the sky
        Vector3 aim = ctx.aim;
        ctx.aim = ctx.net.transform.forward;
        base.ServerApply(ctx);
        ctx.aim = aim;
        if (!ctx.cancelled) shield.ServerPlaced(ctx.net.Placed[this].GetComponent<PlacedShield>(), placedStrength);
    }

    protected override bool HasRoom(PowerContext ctx, Vector3 position, Quaternion rotation)
    {
        float size = ctx.net.GetComponent<PlayerShield>().Size;
        int count = Physics.OverlapBoxNonAlloc(position + rotation * roomCentre * size, roomHalfSize * size, overlaps, rotation, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (overlaps[i].GetComponentInParent<Movement>() != null) return false;
        return true;
    }
}
