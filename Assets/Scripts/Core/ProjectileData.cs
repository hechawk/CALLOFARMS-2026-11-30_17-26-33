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

    [Tooltip("Stay in walls and scenery after hitting them. Players are still hit as normal.")]
    public bool stickOnImpact = false;
    [Tooltip("Seconds it stays stuck before disappearing. On Expire runs then.")]
    public float stickTime = 5f;

    public PowerEffect[] onImpact;
    public PowerEffect[] onExpire;
    public PowerEffect[] onTick;
    public float tickInterval = 0.5f;

    public float radius = 0.15f;
    public LayerMask hitMask;
}