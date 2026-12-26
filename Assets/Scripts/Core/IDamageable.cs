using UnityEngine;

public interface IDamageable
{
    // Returns true if damage was actually dealt
    bool ServerTakeDamage(in DamageInfo info);
}

public struct DamageInfo
{
    public int amount;
    public ulong attackerClientId;
    public Vector3 hitPoint;
    public Vector3 from;      // where the attack came from, so a shield knows if it's in the way
    public bool shot;         // a bullet, laser or projectile, not melee or an explosion
}