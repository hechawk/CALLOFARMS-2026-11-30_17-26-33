using Unity.Netcode;
using UnityEngine;

[CreateAssetMenu(menuName = "Game/Projectile")]
public class ProjectileData : ScriptableObject
{
    public NetworkObject prefab;          // a network prefab
    public float speed = 25f;
    public float lifetime = 5f;
    public float gravityScale = 0f;       // 0 = straight line, 1 = grenade arc
    public int maxPierce = 0;

    public PowerEffect[] onImpact;
    public PowerEffect[] onExpire;
    public PowerEffect[] onTick;
    public float tickInterval = 0.5f;

    public float radius = 0.15f;
    public LayerMask hitMask;
}