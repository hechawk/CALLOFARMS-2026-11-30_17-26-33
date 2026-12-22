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
}