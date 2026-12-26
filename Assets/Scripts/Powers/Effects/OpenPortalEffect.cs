using UnityEngine;

// Opens a portal on the wall or floor the user aims at. It leads to a random place on the map. See Portal.
// With nothing in reach the power does nothing and costs nothing.
[CreateAssetMenu(menuName = "Game/Effects/Open Portal")]
public class OpenPortalEffect : PowerEffect
{
    public Portal prefab;
    [Tooltip("For a player of normal size")]
    public float reach = 15f;

    public override void ServerApply(PowerContext ctx)
    {
        float size = ctx.UserSize;
        Vector3 user = ctx.net.transform.position;
        bool duelling = DuelArena.Instance != null && DuelArena.Instance.Contains(user);   // no way out of a duel
        if (duelling || !PlaceObjectEffect.TryHit(ctx.origin, ctx.aim, reach * size, out RaycastHit hit)) { ctx.cancelled = true; return; }

        bool flat = Mathf.Abs(hit.normal.y) > 0.7f;
        Vector3 middle = hit.point;
        if (!flat)
        {
            // Not halfway into the floor: people have to be able to walk in
            float radius = prefab.Radius * size;
            if (PlaceObjectEffect.TryHit(middle + hit.normal * 0.2f, Vector3.down, radius, out RaycastHit floor)) middle += Vector3.up * (radius - floor.distance);
        }

        Vector3 up = flat ? Vector3.ProjectOnPlane(ctx.net.transform.forward, hit.normal) : Vector3.ProjectOnPlane(Vector3.up, hit.normal);
        if (up.sqrMagnitude < 0.001f) up = Vector3.ProjectOnPlane(Vector3.right, hit.normal);

        Portal portal = Instantiate(prefab, middle + hit.normal * 0.03f, Quaternion.LookRotation(hit.normal, up));
        portal.GetComponent<SizeModifiable>().ServerStartAt(size);
        portal.ServerSetUp(RandomSpot.Find(ctx.net, user), hit.collider);
        portal.NetworkObject.SpawnWithOwnership(ctx.ownerClientId);   // so it goes away if the player leaves
        ctx.point = hit.point;
    }
}
