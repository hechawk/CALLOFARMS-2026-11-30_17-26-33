using UnityEngine;

// Stops time for everything around the player except themselves and their allies, also behind walls. What they shoot or throw meanwhile still moves.
[CreateAssetMenu(menuName = "Game/Effects/Stop Time")]
public class StopTimeEffect : PowerEffect
{
    [Tooltip("For a player of normal size, a bigger player stops more")]
    public float radius = 15f;
    public float seconds = 1f;
    public StoppedTime look;

    public override void ServerApply(PowerContext ctx)
    {
        float reach = radius * ctx.UserSize;
        Vector3 centre = ctx.net.transform.position;
        bool hitSomeone = false;
        foreach (Tempo thing in Tempo.All)
        {
            if (thing.gameObject == ctx.net.gameObject || (ctx.net.Hook != null && thing.gameObject == ctx.net.Hook.gameObject)) continue;
            if (thing.TryGetComponent(out StretchFist fist) && System.Array.IndexOf(ctx.net.Fists, fist) >= 0) continue;
            if (PlayerTeam.Allied(thing, ctx.net)) continue;
            if (Vector3.Distance(thing.transform.position, centre) > reach) continue;
            thing.ServerStop(seconds);
            if (thing.Stopped && thing.TryGetComponent(out Movement _)) hitSomeone = true;
        }
        if (hitSomeone) ctx.net.BroadcastEvent(PlayerEvent.Hit, centre);

        Instantiate(look, centre, Quaternion.identity).ServerShow(reach, seconds);
    }
}
