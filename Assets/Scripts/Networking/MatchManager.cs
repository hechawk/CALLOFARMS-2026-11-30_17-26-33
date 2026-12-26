using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

public enum MatchState : byte { Waiting, Running, Ended }

// One row of the scoreboard. NetworkList needs IEquatable.
public struct PlayerScore : INetworkSerializable, IEquatable<PlayerScore>
{
    public ulong clientId;
    public int kills;
    public int deaths;

    public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
    {
        s.SerializeValue(ref clientId);
        s.SerializeValue(ref kills);
        s.SerializeValue(ref deaths);
    }

    public bool Equals(PlayerScore o) => clientId == o.clientId && kills == o.kills && deaths == o.deaths;
}

public class MatchManager : NetworkBehaviour
{
    public static MatchManager Instance { get; private set; }

    [Header("Rules")]
    [SerializeField] private int killLimit = 10;
    [SerializeField] private float timeLimitSeconds = 300f;   // 0 = no time limit
    [SerializeField] private float respawnDelay = 3f;
    [SerializeField] private float killHeight = -20f;         // falling below this kills you
    [SerializeField] private float endScreenSeconds = 8f;
    [SerializeField] private string lobbySceneName = "LobbyScene";

    // ---- Replicated to everyone (read these from your HUD) ----
    public NetworkVariable<MatchState> State = new(MatchState.Waiting);
    public NetworkVariable<int> SecondsLeft = new();
    public NetworkVariable<ulong> WinnerClientId = new(ulong.MaxValue);   // MaxValue = nobody
    public NetworkList<PlayerScore> Scores = new();

    // ---- Events ----
    public event Action<ulong, ulong> KillFeed;           // all clients: killer, victim (killer = MaxValue for no killer)
    public event Action<ulong> ServerPlayerDied;          // server only
    public event Action<ulong> ServerPlayerRespawned;     // server only

    // ---- Server-only state ----
    private readonly Dictionary<ulong, Health> players = new();
    private readonly Dictionary<ulong, Action<ulong>> handlers = new();
    private SpawnPoint[] spawnPoints = Array.Empty<SpawnPoint>();
    private float timeRemaining;

    public int KillLimit => killLimit;
    public float RespawnDelay => respawnDelay;

    public override void OnNetworkSpawn()
    {
        Instance = this;
        if (!IsServer) return;

        spawnPoints = FindObjectsByType<SpawnPoint>();
        NetworkManager.OnClientDisconnectCallback += OnClientDisconnect;
    }

    public override void OnNetworkDespawn()
    {
        if (Instance == this) Instance = null;
        if (!IsServer) return;

        if (NetworkManager != null)
            NetworkManager.OnClientDisconnectCallback -= OnClientDisconnect;

        foreach (var kv in handlers)
            if (players.TryGetValue(kv.Key, out var h) && h != null)
                h.ServerDied -= kv.Value;

        players.Clear();
        handlers.Clear();
    }

    // ------------------------------------------------------------------
    // Called by MatchmakingManager when it spawns the players
    // ------------------------------------------------------------------

    public void ServerRegisterPlayer(ulong clientId, Health health)
    {
        if (!IsServer || players.ContainsKey(clientId)) return;

        players[clientId] = health;
        Scores.Add(new PlayerScore { clientId = clientId });

        Action<ulong> handler = attacker => OnPlayerDied(clientId, attacker);
        handlers[clientId] = handler;
        health.ServerDied += handler;
    }

    public void ServerBeginMatch()
    {
        if (!IsServer) return;

        timeRemaining = timeLimitSeconds;
        SecondsLeft.Value = Mathf.CeilToInt(timeRemaining);
        State.Value = MatchState.Running;
    }

    // ------------------------------------------------------------------
    // Match flow
    // ------------------------------------------------------------------

    private void Update()
    {
        if (!IsServer || State.Value != MatchState.Running || timeLimitSeconds <= 0f) return;

        timeRemaining -= Time.deltaTime;

        int secs = Mathf.Max(0, Mathf.CeilToInt(timeRemaining));
        if (secs != SecondsLeft.Value) SecondsLeft.Value = secs;   // only write when it changes, to save bandwidth

        if (timeRemaining <= 0f) EndMatch(TopScorer());
    }

    private void FixedUpdate()
    {
        if (!IsServer || State.Value != MatchState.Running) return;

        foreach (var kv in players)
        {
            var h = kv.Value;
            if (h == null || h.IsDead || h.transform.position.y >= killHeight) continue;

            h.ServerTakeDamage(new DamageInfo
            {
                amount = h.Max,
                attackerClientId = ulong.MaxValue,   // nobody gets the kill
                hitPoint = h.transform.position
            });
        }
    }

    private void OnPlayerDied(ulong victim, ulong attacker)
    {
        if (State.Value != MatchState.Running) return;

        AddScore(victim, 0, 1);

        // Suicides and non-player damage give no kill
        bool credited = attacker != victim && players.ContainsKey(attacker);
        if (credited) AddScore(attacker, 1, 0);

        KillRpc(credited ? attacker : ulong.MaxValue, victim);
        ServerPlayerDied?.Invoke(victim);

        if (credited && GetKills(attacker) >= killLimit)
        {
            EndMatch(attacker);
            return;
        }

        StartCoroutine(RespawnAfterDelay(victim));
    }

    private IEnumerator RespawnAfterDelay(ulong clientId)
    {
        yield return new WaitForSeconds(respawnDelay);

        if (State.Value != MatchState.Running) yield break;
        if (!players.TryGetValue(clientId, out var health) || health == null) yield break;

        // Before the teleport, which also sends the scale
        var size = health.GetComponent<SizeModifiable>();
        if (size != null) size.ServerResetScale();

        var movement = health.GetComponent<Movement>();
        if (movement != null) movement.ServerTeleport(ServerPickSpawn(clientId));

        health.ServerResetHealth();

        var powers = health.GetComponent<PowerController>();
        if (powers != null) powers.ServerResetAmmo();

        ServerPlayerRespawned?.Invoke(clientId);
    }

    private void EndMatch(ulong winner)
    {
        if (State.Value == MatchState.Ended) return;

        WinnerClientId.Value = winner;
        State.Value = MatchState.Ended;

        StopAllCoroutines();   // cancels any pending respawns
        StartCoroutine(ReturnToLobby());
    }

    private IEnumerator ReturnToLobby()
    {
        yield return new WaitForSeconds(endScreenSeconds);

        foreach (var client in NetworkManager.ConnectedClientsList)
        {
            var obj = client.PlayerObject;
            if (obj != null && obj.IsSpawned) obj.Despawn(true);
        }

        if (MatchmakingManager.Instance != null) MatchmakingManager.Instance.ReopenSession();

        NetworkManager.SceneManager.LoadScene(lobbySceneName, LoadSceneMode.Single);
    }

    private void OnClientDisconnect(ulong clientId)
    {
        if (players.TryGetValue(clientId, out var h) && h != null &&
            handlers.TryGetValue(clientId, out var handler))
            h.ServerDied -= handler;

        players.Remove(clientId);
        handlers.Remove(clientId);
        // Their scoreboard row stays, so the final results still show them
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    // Picks the spawn point furthest from any living player
    public Vector3 ServerPickSpawn(ulong forClient)
    {
        if (spawnPoints.Length == 0) return Vector3.zero;

        SpawnPoint best = null;
        float bestDistance = -1f;

        foreach (var sp in spawnPoints)
        {
            float nearest = float.MaxValue;
            foreach (var kv in players)
            {
                if (kv.Key == forClient || kv.Value == null || kv.Value.IsDead) continue;
                nearest = Mathf.Min(nearest, Vector3.Distance(sp.transform.position, kv.Value.transform.position));
            }

            if (nearest > bestDistance) { bestDistance = nearest; best = sp; }
        }

        // Nobody else alive: every point ties, so pick one at random
        if (bestDistance == float.MaxValue)
            best = spawnPoints[UnityEngine.Random.Range(0, spawnPoints.Length)];

        return best.transform.position;
    }

    private void AddScore(ulong clientId, int kills, int deaths)
    {
        for (int i = 0; i < Scores.Count; i++)
        {
            if (Scores[i].clientId != clientId) continue;
            var s = Scores[i];
            s.kills += kills;
            s.deaths += deaths;
            Scores[i] = s;
            return;
        }
    }

    private int GetKills(ulong clientId)
    {
        for (int i = 0; i < Scores.Count; i++)
            if (Scores[i].clientId == clientId) return Scores[i].kills;
        return 0;
    }

    private ulong TopScorer()
    {
        ulong best = ulong.MaxValue;
        int bestKills = -1;
        for (int i = 0; i < Scores.Count; i++)
        {
            if (Scores[i].kills > bestKills) { bestKills = Scores[i].kills; best = Scores[i].clientId; }
        }
        return best;
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void KillRpc(ulong killer, ulong victim) => KillFeed?.Invoke(killer, victim);
}