using Unity.Netcode;
using UnityEngine;

// Being teleported by a Portal Gun or through a wall. Every player has it. The server moves them; every client shows it.
public class PlayerWarp : NetworkBehaviour
{
    [Tooltip("Where they disappear and where they appear")]
    [SerializeField] private ParticleSystem puff;
    [Tooltip("Seconds before a portal works on them again")]
    [SerializeField] private float pause = 1f;

    private const float FlashTime = 0.25f;

    private PlayerNetwork net;
    private Movement movement;
    private Health health;
    private CharacterController body;
    private SizeModifiable size;
    private PlayerLoadout loadout;
    private PlayerBody playerBody;

    private float warpedAt = -10f;     // on the server
    private float flashUntil;
    private bool prepared;

    public bool IsFlashing => Time.time < flashUntil;    // their own screen, see GameHUD
    public CharacterController Body => body;
    public float Size => size.Current.Value;

    // Server only
    public bool ServerCanWarp => !health.IsDead && movement.CanAct && Time.time >= warpedAt + pause;

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        movement = GetComponent<Movement>();
        health = GetComponent<Health>();
        body = GetComponent<CharacterController>();
        size = GetComponent<SizeModifiable>();
        loadout = GetComponent<PlayerLoadout>();
        playerBody = GetComponent<PlayerBody>();
    }

    // The map of where people can stand takes a moment, so it's started long before the first teleport
    private void Update()
    {
        if (prepared || !IsSpawned || !IsServer || !playerBody.Applied) return;
        prepared = true;
        for (int slot = 0; slot < 4; slot++)
        {
            Power power = PowerController.PowerAt(slot < 2 ? loadout.leftArm : loadout.rightArm, slot % 2);
            if (power == null || power.effects == null) continue;
            if (System.Array.Exists(power.effects, e => e is OpenPortalEffect or SpawnWarpShotEffect)) WalkMap.Prepare();
        }
    }

    // ground: where their feet go. Someone may be standing there, so right next to it is fine too. False if there's no room at all.
    public bool ServerWarp(Vector3 ground)
    {
        if (!IsServer) return false;
        float scale = transform.lossyScale.y, middle = movement.FeetBelow * scale + 0.05f;
        for (int ring = 0; ring <= 3; ring++)
            for (int angle = 0; angle < 360; angle += ring == 0 ? 360 : 45)
            {
                Vector3 at = ground + Quaternion.Euler(0f, angle, 0f) * Vector3.forward * (ring * 0.9f * scale);
                if (ring > 0)
                {
                    // Not through a wall, and still on the ground
                    if (Physics.Linecast(ground + Vector3.up * 0.5f, at + Vector3.up * 0.5f, ~((1 << gameObject.layer) | (1 << 2)), QueryTriggerInteraction.Ignore)) continue;
                    if (!PlaceObjectEffect.TryHit(at + Vector3.up * 0.5f, Vector3.down, 1.5f, out RaycastHit floor)) continue;
                    at = floor.point;
                }
                if (!TeleportEffect.TryFindRoom(body, at + Vector3.up * middle, Vector3.zero, out Vector3 position)) continue;

                ServerWarpTo(position);
                return true;
            }
        return false;
    }

    // position: exactly where they'll be, so check that there's room
    public void ServerWarpTo(Vector3 position)
    {
        if (!IsServer) return;
        Vector3 from = transform.position;
        warpedAt = Time.time;
        GetComponent<PlayerDuel>().ServerLetGo();   // a hook or fist would pull them back
        movement.ServerTeleport(position);
        WarpedRpc(from, position);
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void WarpedRpc(Vector3 from, Vector3 to)
    {
        Instantiate(puff, from, Quaternion.identity);
        Instantiate(puff, to, Quaternion.identity);
        if (IsOwner && NetworkObject.IsPlayerObject) flashUntil = Time.time + FlashTime;
    }
}
