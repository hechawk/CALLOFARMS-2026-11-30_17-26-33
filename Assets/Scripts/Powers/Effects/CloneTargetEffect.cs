using UnityEngine;

// Copies what the player aims at: an object, a creature or a player. Using it again puts the copy down.
// Creatures fight for whoever placed them. A player is only a decoy.
[CreateAssetMenu(menuName = "Game/Effects/Clone Target")]
public class CloneTargetEffect : PowerEffect
{
    [Header("Copying")]
    [Tooltip("For players of normal size")]
    public float range = 25f;
    [Tooltip("Higher = easier to aim at something")]
    public float aimRadius = 0.3f;
    [Tooltip("Parts of the map can't be bigger, in metres")]
    public float maxSize = 9f;
    [Tooltip("Seconds between copying and placing")]
    public float copyTime = 0.4f;

    [Header("Placing")]
    [Tooltip("How far away it can be put down")]
    public float reach = 10f;
    [Tooltip("Placing one more removes the oldest")]
    [Min(1)] public int most = 3;
    [Tooltip("Seconds until a copy disappears")]
    public float lifetime = 40f;
    public float placeCooldown = 6f;

    [Header("Copies")]
    public PlayerClone decoy;
    public float decoyHealth = 60f;
    public ClonedObject mapPiece;
    public ParticleSystem puff;

    public override void ServerApply(PowerContext ctx)
    {
        ctx.cooldownLater = true;
        if (!ctx.net.TryGetComponent(out PlayerCloner cloner) || !cloner.ServerUse(this, ctx)) ctx.cancelled = true;
    }
}
