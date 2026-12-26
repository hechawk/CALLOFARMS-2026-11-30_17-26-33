using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// The Dog Tracker's passive: its player sees the footsteps of enemies, and nobody else does.
// Their own client works them out from how everyone moves, so nothing extra is sent.
public class PlayerTracker : NetworkBehaviour
{
    [Tooltip("A left foot, pointing up")]
    [SerializeField] private Material print;
    [SerializeField] private Color color = new Color(1f, 0.3f, 0.02f, 1f);
    [Tooltip("Seconds until a footstep is gone. It gets fainter, so the brightest are the newest.")]
    [SerializeField] private float lifetime = 6f;

    [Header("In metres, at normal size")]
    [SerializeField] private float stepLength = 1.05f;
    [SerializeField] private float footLength = 0.75f;
    [Tooltip("From the middle to each foot")]
    [SerializeField] private float footApart = 0.2f;

    private class Trail
    {
        public Movement player;
        public PlayerNetwork net;
        public Health health;
        public Vector3 last;
        public bool left;
    }

    private const float LookInterval = 0.5f;
    private const float Jump = 4f;              // further in one frame isn't walking

    private PlayerDog dog;
    private PlayerNetwork net;
    private PlayerAds ads;
    private readonly List<Trail> trails = new();
    private Footprints prints;
    private float nextLook;

    private void Awake()
    {
        dog = GetComponent<PlayerDog>();
        net = GetComponent<PlayerNetwork>();
        ads = GetComponent<PlayerAds>();
    }

    public override void OnNetworkDespawn()
    {
        if (prints != null) Destroy(prints.gameObject);
    }

    private void Update()
    {
        if (!IsSpawned || !IsOwner || !NetworkObject.IsPlayerObject || dog.Settings == null) return;
        if (prints == null) prints = Footprints.Create(print, lifetime, transform);
        prints.Visible = !ads.IsJammed;

        if (Time.time >= nextLook)
        {
            nextLook = Time.time + LookInterval;
            FindPlayers();
        }
        for (int i = trails.Count - 1; i >= 0; i--)
        {
            if (trails[i].player == null) trails.RemoveAt(i);
            else Follow(trails[i]);
        }
    }

    private void FindPlayers()
    {
        foreach (Movement player in FindObjectsByType<Movement>())
            if (player.gameObject != gameObject && !trails.Exists(t => t.player == player))
                trails.Add(new Trail { player = player, net = player.GetComponent<PlayerNetwork>(), health = player.GetComponent<Health>(), last = player.transform.position });
    }

    private void Follow(Trail trail)
    {
        Vector3 at = trail.player.transform.position, moved = at - trail.last;
        moved.y = 0f;
        float size = trail.player.transform.lossyScale.y;
        if (moved.magnitude < stepLength * size) return;

        trail.last = at;
        if (moved.magnitude > Jump * Mathf.Max(1f, size) || !LeavesTracks(trail)) return;

        trail.left = !trail.left;
        Vector3 foot = at + Vector3.Cross(Vector3.up, moved.normalized) * ((trail.left ? -footApart : footApart) * size);
        if (!PlaceObjectEffect.TryHit(foot, Vector3.down, size * 1.35f, out RaycastHit ground)) return;   // in the air
        prints.Add(ground, moved, trail.left, footLength * size, color);
    }

    // Not from allies, or from anyone who is hidden or doesn't look like an enemy
    private bool LeavesTracks(Trail trail)
    {
        const PoseFlags notWalking = PoseFlags.Airborne | PoseFlags.Burrowed | PoseFlags.MissileUp | PoseFlags.MissileDown;
        return !trail.health.IsDead && (trail.net.Pose.Value & notWalking) == 0 && !PlayerTeam.Allied(trail.player, this) &&
            !PlayerDisguise.Fools(trail.player, net) && !DuelArena.Separates(transform.position, trail.player.transform.position);
    }
}
