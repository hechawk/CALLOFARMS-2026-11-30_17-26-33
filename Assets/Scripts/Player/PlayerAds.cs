using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// What the Pop-Up Ads arm does to this player's screen. Only the player themselves knows; GameHUD and AdsView show it.
public class PlayerAds : NetworkBehaviour
{
    private Health health;
    private float jammedUntil;

    public bool IsJammed => Time.time < jammedUntil;
    public event Action<int, float, float> Covered;   // ads, their size, seconds

    private void Awake() => health = GetComponent<Health>();

    // Everyone nearby who isn't behind a wall, all around the player
    public static void ServerHitNearby(PowerContext ctx, float range, Action<PlayerAds> hit)
    {
        bool any = false;
        List<Movement> enemies = PlayerMagnet.FindEnemies(ctx, range * ctx.UserSize, 180f);
        foreach (Movement enemy in enemies)
        {
            if (DuelArena.Separates(ctx.net.transform.position, enemy.transform.position)) continue;
            if (enemy.TryGetComponent(out PlayerDisguise disguise) && disguise.IsObject) continue;   // a hit marker would give them away
            hit(enemy.GetComponent<PlayerAds>());
            any = true;
        }
        if (any) ctx.net.BroadcastEvent(PlayerEvent.Hit, ctx.point);   // hit marker
        else ctx.cooldownLater = true;   // and it never starts
    }

    public void ServerCover(int count, float size, float seconds) => CoverRpc(count, size, seconds);
    public void ServerJam(float seconds) => JamRpc(seconds);

    [Rpc(SendTo.Owner)]
    private void CoverRpc(int count, float size, float seconds)
    {
        if (!health.IsDead) Covered?.Invoke(count, size, seconds);
    }

    [Rpc(SendTo.Owner)]
    private void JamRpc(float seconds)
    {
        if (health.IsDead) return;
        jammedUntil = Mathf.Max(jammedUntil, Time.time + seconds);
        if (TryGetComponent(out PlayerSpotter spotter)) spotter.ForgetMarks();
    }

    private void Update()
    {
        if (jammedUntil > 0f && health.IsDead) jammedUntil = 0f;   // a new life starts clean
    }
}
