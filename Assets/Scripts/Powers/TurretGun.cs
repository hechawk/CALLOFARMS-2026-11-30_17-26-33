using UnityEngine;

// Finds enemies and shoots at them, for a turret on the ground or in the hand. Server only.
public class TurretGun
{
    private readonly TurretPlaceEffect settings;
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
    {
        this.settings = settings;
        this.owner = owner;
        ownerShield = owner.GetComponent<PlayerShield>();
    }

    // Call every physics step. Keeps its target until it's gone or out of sight, then takes the nearest one.
    // maxAngle: how far from forward they can be, 180 = all around.
    public bool Track(Vector3 from, Vector3 forward, float maxAngle, Turret self)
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
        lockedOnAt = clock + settings.lockOnTime;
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
    public Vector3 Shoot(Vector3 from, Vector3 direction, float size, Turret self)
    {
        Vector2 off = Random.insideUnitCircle * Mathf.Tan(settings.spread * Mathf.Deg2Rad);
        direction = (Quaternion.LookRotation(direction) * new Vector3(off.x, off.y, 1f)).normalized;

        float reach = settings.range * 1.5f;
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
            amount = Mathf.Max(1, Mathf.RoundToInt(settings.damage * size)),
            attackerClientId = owner.OwnerClientId,
            hitPoint = hit.point,
            from = from
        });
        if (hurt) owner.BroadcastEvent(PlayerEvent.Hit, hit.point);
        return hit.point;
    }

    private bool CanSee(Movement player, Vector3 from, Vector3 forward, float maxAngle, Turret self, out Vector3 point)
    {
        point = player.transform.position;
        if (player.gameObject == owner.gameObject || player.Transformed || player.GetComponent<Health>().IsDead) return false;
        Vector3 to = point - from;
        if (to.magnitude > settings.range || Vector3.Angle(to, forward) > maxAngle) return false;
        if (IsClear(from, point, self)) return true;

        point += Vector3.up * (0.7f * player.transform.lossyScale.y);   // the head
        return IsClear(from, point, self);
    }

    private bool IsClear(Vector3 from, Vector3 to, Turret self)
    {
        Vector3 way = to - from;
        int scenery = ~((1 << owner.gameObject.layer) | (1 << 2));   // not players, and not bubbles
        int count = Physics.RaycastNonAlloc(from, way.normalized, hits, way.magnitude, scenery, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (!PassesThrough(hits[i].collider, self)) return false;
        return true;
    }

    // Itself, things stuck in walls, and its owner's own planted shield, so it can shoot from behind it
    private bool PassesThrough(Collider collider, Turret self)
    {
        if (self != null && collider.transform.IsChildOf(self.transform)) return true;
        if (collider.GetComponentInParent<Projectile>() != null) return true;
        var shield = collider.GetComponentInParent<PlacedShield>();
        return shield != null && shield.Owner != null && shield.Owner == ownerShield;
    }
}
