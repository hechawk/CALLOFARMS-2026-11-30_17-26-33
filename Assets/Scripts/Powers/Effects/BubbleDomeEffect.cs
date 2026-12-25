using UnityEngine;

// Puts a bubble around the player that stops attacks from outside. It stays where it was made.
[CreateAssetMenu(menuName = "Game/Effects/Bubble Dome")]
public class BubbleDomeEffect : PowerEffect
{
    public BubbleDome prefab;
    public float time = 4f;
    [Tooltip("Damage it takes before it pops")]
    public float strength = 150f;

    public override void ServerApply(PowerContext ctx)
    {
        BubbleDome dome = Instantiate(prefab, ctx.net.transform.position, Quaternion.identity);
        dome.ServerStart(time, strength, ctx.UserSize);
        dome.NetworkObject.SpawnWithOwnership(ctx.ownerClientId);   // so it goes away if the player leaves
    }
}
