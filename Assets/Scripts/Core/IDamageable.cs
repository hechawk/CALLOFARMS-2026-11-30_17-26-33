using UnityEngine;

public interface IDamageable
{
    void ServerTakeDamage(in DamageInfo info);
}

public struct DamageInfo
{
    public int amount;
    public ulong attackerClientId;
    public Vector3 hitPoint;
}