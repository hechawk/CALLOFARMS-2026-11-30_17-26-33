using Unity.Netcode;
using UnityEngine;

// First use throws the hook. Using it again once it has caught something pulls the player there.
// The cooldown starts when the hook is back.
[CreateAssetMenu(menuName = "Game/Effects/Grapple Throw")]
public class GrappleThrowEffect : PowerEffect
{
    [Tooltip("A network prefab with a GrappleHook")]
    public NetworkObject prefab;

    [Header("Throw")]
    public float speed = 50f;
    public float range = 30f;
    [Tooltip("Higher = easier to hit with")]
    public float radius = 0.25f;
    [Tooltip("The rope lets go when it gets this long")]
    public float maxRope = 40f;
    public float returnSpeed = 70f;
    [Tooltip("How much it wears down a shield that blocks it")]
    public float shieldDamage = 10f;

    [Header("Pulling")]
    public float pullSelfSpeed = 22f;
    public float pullEnemySpeed = 18f;
    [Tooltip("How far apart two players end up")]
    public float playerGap = 1.8f;
    [Tooltip("Jump out of the pull with this much extra height")]
    public float jumpBoost = 5f;
    [Tooltip("Small hop on reaching a wall, to get over its edge")]
    public float wallHop = 5f;

    [Header("Seconds it stays hooked without being used")]
    public float holdWall = 8f;
    public float holdPlayer = 4f;

    public override void ServerApply(PowerContext ctx)
    {
        ctx.cooldownLater = true;
        GrappleHook hook = ctx.net.Hook;
        if (hook != null)
        {
            if (!hook.ServerPullSelf()) ctx.cancelled = true;
            ctx.animateSlot = ctx.slot ^ 1;   // the pull animation is on the hand's other power
            return;
        }

        NetworkObject thrown = Instantiate(prefab, ctx.origin, Quaternion.LookRotation(ctx.aim));
        thrown.GetComponent<GrappleHook>().ServerThrow(this, ctx);
    }
}
