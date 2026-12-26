using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// The Magnet Arm while it's on: the server pulls players and bends projectiles, every client sees the field.
public class PlayerMagnet : NetworkBehaviour
{
    [Tooltip("Follow the player while the magnet is on. Set them to loop.")]
    [SerializeField] private ParticleSystem attractLook;
    [SerializeField] private ParticleSystem pullLook;

    private readonly NetworkVariable<bool> attracting = new();
    private readonly NetworkVariable<bool> pulling = new();

    private Movement movement;
    private Health health;
    private ParticleSystem attractShown, pullShown;

    // Server only
    private float attractUntil, attractRange, attractStrength;
    private MagnetPullEffect pull;
    private float pullUntil;
    private readonly List<Movement> pulled = new();

    private static readonly RaycastHit[] hits = new RaycastHit[16];

    private void Awake()
    {
        movement = GetComponent<Movement>();
        health = GetComponent<Health>();
    }

    // ---------------- Server ----------------

    // Everyone in range who isn't on their side or behind a wall. maxAngle: how far off the aim they can be, 180 = all around.
    public static List<Movement> FindEnemies(PowerContext ctx, float range, float maxAngle)
    {
        var found = new List<Movement>();
        int scenery = ~((1 << ctx.net.gameObject.layer) | (1 << 2));
        foreach (Movement other in FindObjectsByType<Movement>())
        {
            if (other.gameObject == ctx.net.gameObject || PlayerTeam.Allied(other, ctx.net) || other.Transformed || other.GetComponent<Health>().IsDead) continue;

            Vector3 to = other.transform.position - ctx.origin;
            if (to.magnitude > range || Vector3.Angle(to, ctx.aim) > maxAngle) continue;

            Vector3 head = other.transform.position + Vector3.up * (0.7f * other.transform.lossyScale.y);
            if (IsClear(ctx.origin, other.transform.position, scenery) || IsClear(ctx.origin, head, scenery)) found.Add(other);
        }
        return found;
    }

    // Shurikens stuck in the way don't count as a wall
    private static bool IsClear(Vector3 from, Vector3 to, int scenery)
    {
        Vector3 way = to - from;
        int count = Physics.RaycastNonAlloc(from, way.normalized, hits, way.magnitude, scenery, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (hits[i].collider.GetComponentInParent<Projectile>() == null) return false;
        return true;
    }

    public void ServerAttract(float seconds, float range, float strength)
    {
        attractUntil = Time.time + seconds;
        attractRange = range;
        attractStrength = strength;
        attracting.Value = true;
    }

    public void ServerPull(MagnetPullEffect effect, List<Movement> targets)
    {
        LetGo();
        pull = effect;
        pullUntil = Time.time + effect.time;
        pulled.AddRange(targets);
        pulling.Value = true;
    }

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned) return;
        if (movement.Stopped)
        {
            attractUntil += Time.fixedDeltaTime;
            pullUntil += Time.fixedDeltaTime;
            return;
        }
        bool off = health.IsDead || !movement.CanAct;

        if (attracting.Value)
        {
            if (off || Time.time >= attractUntil) attracting.Value = false;
            else BendProjectiles();
        }
        if (pulling.Value)
        {
            if (off || Time.time >= pullUntil) LetGo();
            else PullPlayers();
        }
    }

    private void BendProjectiles()
    {
        foreach (Projectile projectile in Projectile.Flying)
            if (projectile.Thrower != NetworkObject && Vector3.Distance(projectile.transform.position, transform.position) <= attractRange)
                projectile.ServerBendTowards(transform.position, attractStrength);
        foreach (FoundGun gun in FoundGun.All)
            if (Vector3.Distance(gun.transform.position, transform.position) <= attractRange)
                gun.ServerBendTowards(transform.position, attractStrength);
    }

    private void PullPlayers()
    {
        for (int i = pulled.Count - 1; i >= 0; i--)
        {
            Movement other = pulled[i];
            if (other == null) { pulled.RemoveAt(i); continue; }

            Vector3 away = other.transform.position - transform.position;
            bool arrived = away.magnitude <= pull.gap + 0.1f;
            if (!arrived && other.ServerPull(this, transform.position + away.normalized * pull.gap, pull.speed)) continue;

            other.ServerStopPull(this);
            if (arrived) other.ServerLaunch(Vector3.zero);   // stop right there
            pulled.RemoveAt(i);
        }
        if (pulled.Count == 0) pulling.Value = false;
    }

    private void LetGo()
    {
        foreach (Movement other in pulled)
            if (other != null) other.ServerStopPull(this);
        pulled.Clear();
        pulling.Value = false;
    }

    public override void OnNetworkDespawn()
    {
        if (IsServer) LetGo();
        if (attractShown != null) Destroy(attractShown.gameObject);
        if (pullShown != null) Destroy(pullShown.gameObject);
    }

    // ---------------- Every client ----------------

    private void LateUpdate()
    {
        if (!IsSpawned) return;
        Show(ref attractShown, attractLook, attracting.Value);
        Show(ref pullShown, pullLook, pulling.Value);
    }

    // Not a child of the player, whose own body is hidden from them
    private void Show(ref ParticleSystem look, ParticleSystem prefab, bool on)
    {
        if (look == null)
        {
            if (!on) return;
            look = Instantiate(prefab);
        }
        look.transform.position = transform.position;
        if (on && !look.isEmitting) look.Play();
        else if (!on && look.isEmitting) look.Stop(true, ParticleSystemStopBehavior.StopEmitting);
    }
}
