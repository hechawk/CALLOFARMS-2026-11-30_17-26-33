using UnityEngine;

// Picks up the gun the player looks at. It then takes the place of this arm's powers until it's empty or thrown away.
[CreateAssetMenu(menuName = "Game/Effects/Gun Pick Up")]
public class GunPickUpEffect : PowerEffect
{
    [Tooltip("Metres. Further for big players.")]
    public float reach = 3.5f;

    public override void ServerApply(PowerContext ctx)
    {
        ctx.animateSlot = -1;
        FoundGun gun = FoundGun.Find(ctx.origin, ctx.aim, ctx.UserSize, reach);
        if (gun == null || !ctx.net.TryGetComponent(out PlayerFoundGuns hands)) { ctx.cancelled = true; return; }
        hands.ServerPickUp(ctx.hand, gun);
    }
}
