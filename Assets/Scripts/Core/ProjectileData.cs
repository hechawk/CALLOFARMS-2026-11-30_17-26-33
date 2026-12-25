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
    [Tooltip("Curves towards an enemy who is using the Magnet Arm")]
    public bool magnetic = true;

    [Tooltip("Thrown by someone big it's big too. Size changes the damage, or the radius of a blast.")]
    public bool thrownAtPlayerSize = true;

    [Tooltip("Stay in walls and scenery after hitting them. Players are still hit as normal.")]
    public bool stickOnImpact = false;
    [Tooltip("Seconds it stays stuck before disappearing. On Expire runs then.")]
    public float stickTime = 5f;

    [Tooltip("Speed kept when bouncing off walls and floors, for grenades. 0 = doesn't bounce. On Impact then only runs for players, and On Expire when the lifetime is up.")]
    [Range(0f, 1f)] public float bounce = 0f;

    public PowerEffect[] onImpact;
    public PowerEffect[] onExpire;
    public PowerEffect[] onTick;
    public float tickInterval = 0.5f;

    public float radius = 0.15f;
    public LayerMask hitMask;
}