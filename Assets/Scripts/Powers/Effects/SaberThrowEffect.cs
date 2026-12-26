using Unity.Netcode;
using UnityEngine;

// Throws the lightsaber. It cuts everyone in its path, there and on the way back. The cooldown starts when it's in the hand again.
[CreateAssetMenu(menuName = "Game/Effects/Saber Throw")]
public class SaberThrowEffect : PowerEffect
{
    [Tooltip("A network prefab with a ThrownSaber")]
    public NetworkObject prefab;
    [Header("At normal size. Rays can change it while it flies.")]
    public float damage = 40f;
    public float range = 15f;
    public float speed = 22f;
    public float returnSpeed = 28f;
    [Tooltip("How far from its middle it still cuts")]
    public float radius = 1f;

    public override void ServerApply(PowerContext ctx)
    {
        if (!ctx.net.TryGetComponent(out PlayerSaber saber) || !saber.InHand || saber.ServerBlocking) { ctx.cancelled = true; return; }
        ctx.cooldownLater = true;
        ctx.animateSlot = saber.Hand * 2;   // the arm that holds it swings

        NetworkObject thrown = Instantiate(prefab, ctx.origin + ctx.aim * (0.5f * ctx.UserSize), Quaternion.LookRotation(ctx.aim));
        thrown.GetComponent<ThrownSaber>().ServerThrow(this, ctx, saber);
    }
}
