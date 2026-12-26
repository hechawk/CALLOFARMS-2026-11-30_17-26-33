using Unity.Netcode;
using UnityEngine;

// The Wall Scanner's scan. Every player has it, because anyone can be scanned. The glow around them is in PlayerSpotter.
public class PlayerScanner : NetworkBehaviour
{
    [Tooltip("The ring that spreads out over the ground and walls")]
    [SerializeField] private ScanWave wave;
    [Tooltip("Metres per second")]
    [SerializeField] private float waveSpeed = 40f;
    [Tooltip("Seconds someone sees that they were scanned")]
    [SerializeField] private float noticeTime = 2f;

    private Movement movement;
    private Health health;
    private float noticeFrom, noticeUntil;

    public bool IsNoticing => Time.time >= noticeFrom && Time.time < noticeUntil;    // their own screen, see GameHUD

    private void Awake()
    {
        movement = GetComponent<Movement>();
        health = GetComponent<Health>();
    }

    // Shows every enemy in range to this player and everyone on their side, also through walls
    public void ServerScan(float range, float seconds)
    {
        if (!IsServer) return;
        Vector3 from = transform.position;
        PlayerSpotter[] viewers = FindObjectsByType<PlayerSpotter>();
        foreach (PlayerScanner other in FindObjectsByType<PlayerScanner>())
        {
            float distance = Vector3.Distance(from, other.transform.position);
            if (other == this || distance > range || other.health.IsDead || other.movement.Transformed) continue;   // underground isn't behind a wall
            if (PlayerTeam.Allied(this, other) || DuelArena.Separates(from, other.transform.position)) continue;

            float delay = distance / waveSpeed;   // when the ring gets there
            foreach (PlayerSpotter viewer in viewers)
                if (viewer.gameObject == gameObject || PlayerTeam.Allied(this, viewer)) viewer.ServerShowScanned(other.NetworkObject, delay, seconds);
            other.NoticeRpc(delay);
        }
        WaveRpc(from, range);
    }

    [Rpc(SendTo.Owner)]
    private void NoticeRpc(float delay)
    {
        noticeFrom = Time.time + delay;
        noticeUntil = noticeFrom + noticeTime;
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void WaveRpc(Vector3 from, float range) => Instantiate(wave, from, Quaternion.identity).Play(range, waveSpeed);
}
