using UnityEngine;

// Throws the grenade the player is holding, then gives them another one at random. See PlayerGrenades.
[CreateAssetMenu(menuName = "Game/Effects/Grenade Throw")]
public class GrenadeThrowEffect : PowerEffect
{
    [System.Serializable]
    public struct Grenade
    {
        public string name;
        public ProjectileData projectile;
        [Tooltip("Colour of the one in the hand")]
        public Material material;
    }

    public Grenade[] grenades;
    [Tooltip("Which of the held item's materials shows the colour")]
    public int materialIndex = 1;

    [Header("Speed multiplier")]
    public float unchargedSpeed = 1f;
    public float fullChargeSpeed = 2.2f;
    [Tooltip("Throws a bit above where the player looks")]
    public float lift = 0.12f;

    public override void ServerApply(PowerContext ctx)
    {
        if (!ctx.net.TryGetComponent(out PlayerGrenades held) || grenades.Length == 0) { ctx.cancelled = true; return; }

        ctx.aim = (ctx.aim + Vector3.up * lift).normalized;
        SpawnProjectileEffect.Launch(grenades[held.Current % grenades.Length].projectile, ctx, Mathf.Lerp(unchargedSpeed, fullChargeSpeed, ctx.charge));
        held.ServerSwitch();
    }
}
