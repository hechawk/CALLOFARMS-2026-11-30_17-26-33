using UnityEngine;

// A player's side of the 1v1 Gun. Server only: the challenge they shot, and the gun's cooldown. DuelArena runs the duel itself.
public class PlayerDuel : MonoBehaviour
{
    public PlayerNetwork Net { get; private set; }
    public Movement Movement { get; private set; }
    public Health Health { get; private set; }

    private PowerController powers;
    private PlayerShield shield;

    private ChallengeEffect settings;
    private Projectile shot;
    private bool shotOut, challenged;    // challenged: the duel is their own
    private int slot;

    private void Awake()
    {
        Net = GetComponent<PlayerNetwork>();
        Movement = GetComponent<Movement>();
        Health = GetComponent<Health>();
        powers = GetComponent<PowerController>();
        shield = GetComponent<PlayerShield>();
    }

    // False while the last one is still flying, or they're in a duel
    public bool ServerShoot(ChallengeEffect effect, PowerContext ctx)
    {
        if (shotOut || (DuelArena.Instance != null && DuelArena.Instance.TryGetFighter(Net.NetworkObject, out _))) return false;
        settings = effect;
        slot = ctx.slot;

        // From beside the head, unless there's a wall, to where the crosshair is
        float size = ctx.UserSize;
        Vector3 from = ctx.origin, side = Vector3.Cross(Vector3.up, ctx.aim).normalized * (slot < 2 ? -0.25f : 0.25f);
        Vector3 to = (side + Vector3.down * 0.2f + ctx.aim * 0.8f) * size;
        Vector3 aim = ctx.aim;
        if (!PlaceObjectEffect.TryHit(from, to.normalized, to.magnitude + 0.3f * size, out _))
        {
            aim = (from + ctx.aim * 15f - (from + to)).normalized;
            from += to;
        }

        // A thrown shuriken stays the one to teleport to
        Projectile previous = Net.LastProjectile;
        SpawnProjectileEffect.Launch(effect.projectile, new PowerContext { net = Net, ownerClientId = ctx.ownerClientId, origin = from, aim = aim }, 1f);
        shot = Net.LastProjectile;
        Net.LastProjectile = previous;
        shotOut = true;
        return true;
    }

    // Their challenge hit something
    public void ServerHit(PowerContext ctx)
    {
        if (ctx.targets.Count == 0) return;
        if (ctx.targets[0].TryGetComponent(out Bubble bubble)) { bubble.ServerPop(); return; }   // saves whoever is inside
        var other = ctx.targets[0].GetComponentInParent<PlayerDuel>();
        if (other == null || other == this || DuelArena.Instance == null) return;
        if (other.Health.ServerProtected || other.shield.ServerAbsorb(ctx.from, 0f)) return;
        if (!DuelArena.Instance.ServerChallenge(this, other)) return;

        challenged = true;
        Net.BroadcastEvent(PlayerEvent.Hit, ctx.point);   // hit marker
    }

    private void FixedUpdate()
    {
        if (!shotOut || (shot != null && shot.IsSpawned)) return;
        shotOut = false;
        powers.ServerStartCooldown(slot, settings.missCooldown);
    }

    // ---------------- Called by DuelArena ----------------

    public void ServerEntered()
    {
        ServerLetGo();
        // Too late for their own challenge, if someone else's brought them here
        if (shot != null && shot.IsSpawned) shot.NetworkObject.Despawn();
        shotOut = false;
    }

    // Nothing may pull them back across the map
    public void ServerLetGo()
    {
        if (Health.ServerBubble != null) Health.ServerBubble.ServerPop();
        if (Net.Hook != null && Net.Hook.IsSpawned) Net.Hook.NetworkObject.Despawn();
        foreach (StretchFist fist in Net.Fists)
            if (fist != null && fist.IsSpawned) fist.NetworkObject.Despawn();
    }

    public void ServerLeft()
    {
        if (challenged) powers.ServerStartCooldown(slot);
        challenged = false;
    }
}
