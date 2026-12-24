using UnityEngine;

// Block attacks from the front for as long as the button is held. Use it on a power with the Hold trigger and a short cooldown.
// These settings also decide how strong the shield is; see PlayerShield.
[CreateAssetMenu(menuName = "Game/Effects/Shield Block")]
public class ShieldBlockEffect : PowerEffect
{
    [Tooltip("Damage it can block before it breaks")]
    public float strength = 100f;
    [Tooltip("How far to each side of the aim it covers, in degrees")]
    [Range(0f, 180f)] public float coverAngle = 60f;
    [Tooltip("Walking speed while blocking. 1 = normal")]
    [Range(0.1f, 1f)] public float walkSpeed = 0.6f;

    [Header("Size, from grow and shrink rays. It covers more or less to match.")]
    [Min(0.1f)] public float minSize = 0.4f;
    [Min(0.1f)] public float maxSize = 2f;

    [Header("Wearing down")]
    [Tooltip("Strength lost per second just from holding it up")]
    public float drain = 10f;
    [Tooltip("Strength regained per second once it's lowered")]
    public float recharge = 20f;
    [Tooltip("Seconds after blocking until it starts recharging")]
    public float rechargeDelay = 1.5f;
    [Tooltip("Seconds until a broken shield is back, at full strength")]
    public float breakTime = 6f;

    public override void ServerApply(PowerContext ctx)
    {
        if (!ctx.net.TryGetComponent(out PlayerShield shield) || !shield.ServerBlock()) ctx.cancelled = true;
    }
}
