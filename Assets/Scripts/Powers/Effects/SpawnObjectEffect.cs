using Unity.Netcode;
using UnityEngine;

// Spawns something for everyone where the power hit, e.g. the look of an explosion. Give the prefab a TemporaryObject so it goes away.
[CreateAssetMenu(menuName = "Game/Effects/Spawn Object")]
public class SpawnObjectEffect : PowerEffect
{
    [Tooltip("A network prefab")]
    public NetworkObject prefab;
    [Tooltip("Put it on the ground if that's at most this far below, e.g. for smoke. 0 = leave it in the air")]
    [Min(0f)] public float dropToGround = 0f;

    private static readonly RaycastHit[] hits = new RaycastHit[16];

    public override void ServerApply(PowerContext ctx) => Instantiate(prefab, Position(ctx.point), Quaternion.identity).Spawn();

    private Vector3 Position(Vector3 point)
    {
        if (dropToGround <= 0f) return point;

        float drop = dropToGround;
        bool found = false;
        int count = Physics.RaycastNonAlloc(point + Vector3.up * 0.1f, Vector3.down, hits, dropToGround + 0.1f, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            if (hits[i].distance > drop + 0.1f || hits[i].collider.GetComponentInParent<NetworkObject>() != null) continue;   // not on top of players
            drop = Mathf.Max(0f, hits[i].distance - 0.1f);
            found = true;
        }
        return found ? point + Vector3.down * drop : point;
    }
}
