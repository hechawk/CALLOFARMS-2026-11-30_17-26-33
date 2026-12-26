using UnityEngine;

// Finds enemies and shoots at them, for a turret on the ground or in the hand, or a toy soldier. Server only.
public class TurretGun
{
    private readonly float range, lockOnTime, spread, damage;
    private readonly PlayerNetwork owner;
    private readonly PlayerShield ownerShield;

    private Movement target;
    private float nextLook, lockedOnAt, nextShot;
    private float clock;   // its own, because time can be slowed or stopped for it

    private const float LookInterval = 0.2f;
    private static readonly RaycastHit[] hits = new RaycastHit[32];

    public Movement Target => target;
    public Vector3 AimPoint { get; private set; }   // the part of the target it can see

    public TurretGun(TurretPlaceEffect settings, PlayerNetwork owner)
        : this(owner, settings.range, settings.lockOnTime, settings.spread, settings.damage) { }

    public TurretGun(PlayerNetwork owner, float range, float lockOnTime, float spread, float damage)
    {
        this.owner = owner;
        this.range = range;
        this.lockOnTime = lockOnTime;
        this.spread = spread;
        this.damage = damage;
        ownerShield = owner.GetComponent<PlayerShield>();
    }

    // Call every physics step. Keeps its target until it's gone or out of sight, then takes the nearest one.
    // maxAngle: how far from forward they can be, 180 = all around.
    public bool Track(Vector3 from, Vector3 forward, float maxAngle, Component self)
    {
        if (target != null && CanSee(target, from, forward, maxAngle, self, out Vector3 point))
        {
            AimPoint = point;
            return true;
        }

        target = null;
        if (clock < nextLook) return false;
        nextLook = clock + LookInterval;

        float nearest = float.MaxValue;
        foreach (Movement player in Object.FindObjectsByType<Movement>())
        {
            float distance = Vector3.Distance(from, player.transform.position);
            if (distance >= nearest || !CanSee(player, from, forward, maxAngle, self, out point)) continue;
            nearest = distance;
            target = player;
            AimPoint = point;
        }
        lockedOnAt = clock + lockOnTime;
        return target != null;
    }

    public void Forget() => target = null;

    // Call every physics step
    public void Advance(float seconds) => clock += seconds;

    // True once per shot, when it has had its target for long enough
    public bool TryFire(float interval)
    {
        if (target == null || clock < lockedOnAt || clock < nextShot) return false;
        nextShot = clock + interval;
        return true;
    }

    // Returns where the shot ended up
    public Vector3 Shoot(Vector3 from, Vector3 direction, float size, Component self)
    {
        Vector2 off = Random.insideUnitCircle * Mathf.Tan(spread * Mathf.Deg2Rad);
        direction = (Quaternion.LookRotation(direction) * new Vector3(off.x, off.y, 1f)).normalized;

        float reach = range * 1.5f;
        int count = Physics.RaycastNonAlloc(from, direction, hits, reach, Physics.AllLayers, QueryTriggerInteraction.Ignore);
        int first = -1;
        for (int i = 0; i < count; i++)
        {
            if (first >= 0 && hits[i].distance >= hits[first].distance) continue;
            if (hits[i].transform.IsChildOf(owner.transform) || PassesThrough(hits[i].collider, self)) continue;
            first = i;
        }
        if (first < 0) return from + direction * reach;

        RaycastHit hit = hits[first];
        var victim = hit.collider.GetComponentInParent<IDamageable>();
        bool hurt = victim != null && victim.ServerTakeDamage(new DamageInfo
        {
            amount = Mathf.Max(1, Mathf.RoundToInt(damage * size)),
            attackerClientId = owner.OwnerClientId,
            hitPoint = hit.point,
            from = from,
            shot = true
        });
        if (hurt) owner.BroadcastEvent(PlayerEvent.Hit, hit.point);
        return hit.point;
    }

    private bool CanSee(Movement player, Vector3 from, Vector3 forward, float maxAngle, Component self, out Vector3 point)
    {
        point = player.transform.position;
        if (player.gameObject == owner.gameObject || PlayerTeam.Allied(player, owner) || player.Transformed || player.GetComponent<Health>().IsDead || PlayerDisguise.Fools(player, owner)) return false;
        Vector3 to = point - from;
        if (to.magnitude > range || Vector3.Angle(to, forward) > maxAngle) return false;
        if (IsClear(from, point, self)) return true;

        point += Vector3.up * (0.7f * player.transform.lossyScale.y);   // the head
        return IsClear(from, point, self);
    }

    private bool IsClear(Vector3 from, Vector3 to, Component self)
    {
        Vector3 way = to - from;
        int scenery = ~((1 << owner.gameObject.layer) | (1 << 2));   // not players, and not bubbles
        int count = Physics.RaycastNonAlloc(from, way.normalized, hits, way.magnitude, scenery, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (!PassesThrough(hits[i].collider, self)) return false;
        return true;
    }

    // Itself, things stuck in walls, its owner's toy soldiers, and their planted shield, so it can shoot from behind it
    private bool PassesThrough(Collider collider, Component self)
    {
        if (self != null && collider.transform.IsChildOf(self.transform)) return true;
        if (collider.GetComponentInParent<Projectile>() != null) return true;
        if (StretchFist.IsOwn(collider, owner)) return true;
        var soldier = collider.GetComponentInParent<ToySoldier>();
        if (soldier != null && (soldier.OwnerClientId == owner.OwnerClientId || PlayerTeam.Allied(soldier.OwnerClientId, owner))) return true;
        var shield = collider.GetComponentInParent<PlacedShield>();
        return shield != null && shield.Owner != null && shield.Owner == ownerShield;
    }
}
