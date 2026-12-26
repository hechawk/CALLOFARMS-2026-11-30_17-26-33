using UnityEngine;

// Leaves a cloud of smoke around the user, who is invisible to enemies while they stay in it. See SmokeHideout.
[CreateAssetMenu(menuName = "Game/Effects/Blow Smoke")]
public class BlowSmokeEffect : PowerEffect
{
    public SmokeHideout prefab;

    public override void ServerApply(PowerContext ctx)
    {
        SmokeHideout cloud = Instantiate(prefab, ctx.net.transform.position, Quaternion.identity);
        cloud.GetComponent<SizeModifiable>().ServerStartAt(ctx.UserSize);
        cloud.NetworkObject.SpawnWithOwnership(ctx.ownerClientId);   // so it goes away if the player leaves
        ctx.net.GetComponent<PlayerSmoke>().ServerBlew(cloud);
    }
}
