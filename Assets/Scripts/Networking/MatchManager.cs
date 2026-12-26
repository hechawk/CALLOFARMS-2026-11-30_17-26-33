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
    public byte team;     // 0 = none

    public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
    {
        s.SerializeValue(ref clientId);
        s.SerializeValue(ref kills);
        s.SerializeValue(ref deaths);
        s.SerializeValue(ref team);
    }

    public bool Equals(PlayerScore o) => clientId == o.clientId && kills == o.kills && deaths == o.deaths && team == o.team;
}

public class MatchManager : NetworkBehaviour
{
    public static MatchManager Instance { get; private set; }

    [Header("Rules")]
    [SerializeField] private int killLimit = 10;
    [Tooltip("Kills a whole team needs in team deathmatch")]
    [SerializeField] private int teamKillLimit = 20;
    [Tooltip("Players on the same side can hurt each other")]
    [SerializeField] private bool friendlyFire;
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
    public NetworkVariable<GameMode> Mode = new();
    public NetworkVariable<byte> WinnerTeam = new();      // 0 = a draw, or no teams
    public NetworkList<int> TeamKills = new();            // for team 1, 2, ... Empty without teams

    // ---- Events ----
    public event Action<ulong, ulong> KillFeed;           // all clients: killer, victim (killer = MaxValue for no killer)
    public event Action<ulong> ServerPlayerDied;          // server only
    public event Action<ulong> ServerPlayerRespawned;     // server only

    // ---- Server-only state ----
    private readonly Dictionary<ulong, Health> players = new();
    private readonly Dictionary<ulong, Action<ulong>> handlers = new();
    private SpawnPoint[] spawnPoints = Array.Empty<SpawnPoint>();
    private float timeRemaining;

    public bool HasTeams => Mode.Value == GameMode.TeamDeathmatch;
    public bool FriendlyFire => friendlyFire;
    public int KillLimit => HasTeams ? teamKillLimit : killLimit;
    public int KillsOf(byte team) => team >= 1 && team <= TeamKills.Count ? TeamKills[team - 1] : 0;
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

    // Before the players are registered
    public void ServerSetMode(GameMode mode)
    {
        if (!IsServer) return;
        Mode.Value = mode;
        TeamKills.Clear();
        for (int i = 0; HasTeams && i < Teams.Count; i++) TeamKills.Add(0);
    }

    public void ServerRegisterPlayer(ulong clientId, Health health, byte team = 0)
    {
        if (!IsServer || players.ContainsKey(clientId)) return;

        players[clientId] = health;
        Scores.Add(new PlayerScore { clientId = clientId, team = team });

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

        if (timeRemaining <= 0f)
        {
            if (HasTeams) EndMatch(ulong.MaxValue, TopTeam());
            else EndMatch(TopScorer());
        }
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

        // Suicides, non-player damage and killing someone on your own side give no kill
        bool credited = attacker != victim && players.TryGetValue(attacker, out Health killer) &&
                        !(players.TryGetValue(victim, out Health victimHealth) && PlayerTeam.Allied(killer, victimHealth));
        if (credited) AddScore(attacker, 1, 0);

        KillRpc(credited ? attacker : ulong.MaxValue, victim);
        ServerPlayerDied?.Invoke(victim);

        if (credited && HasTeams)
        {
            // For the side they're on now: someone taken over by a Team-Builder scores for that team
            byte team = PlayerTeam.Of(attacker) is PlayerTeam scorer && scorer != null ? scorer.FightsFor : (byte)0;
            if (Teams.Exists(team))
            {
                TeamKills[team - 1]++;
                if (TeamKills[team - 1] >= teamKillLimit) { EndMatch(ulong.MaxValue, team); return; }
            }
        }
        else if (credited && GetKills(attacker) >= killLimit)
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
        bool rises = health.TryGetComponent(out PlayerZombies zombies) && zombies.ServerRise();
        if (movement != null)
        {
            if (rises) movement.ServerMoveToFreeSpot(ServerPickSpawn(clientId));   // up again where they fell
            else movement.ServerTeleport(ServerPickSpawn(clientId));
        }

        health.ServerResetHealth();

        var powers = health.GetComponent<PowerController>();
        if (powers != null) powers.ServerResetAmmo();

        ServerPlayerRespawned?.Invoke(clientId);
    }

    private void EndMatch(ulong winner, byte team = 0)
    {
        if (State.Value == MatchState.Ended) return;

        WinnerClientId.Value = winner;
        WinnerTeam.Value = team;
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

    // Picks the spawn point furthest from any living enemy
    public Vector3 ServerPickSpawn(ulong forClient)
    {
        if (spawnPoints.Length == 0) return Vector3.zero;

        players.TryGetValue(forClient, out Health self);
        SpawnPoint best = null;
        float bestDistance = -1f;

        foreach (var sp in spawnPoints)
        {
            float nearest = float.MaxValue;
            foreach (var kv in players)
            {
                if (kv.Key == forClient || kv.Value == null || kv.Value.IsDead || PlayerTeam.Allied(self, kv.Value)) continue;
                nearest = Mathf.Min(nearest, Vector3.Distance(sp.transform.position, kv.Value.transform.position));
            }

            if (nearest > bestDistance) { bestDistance = nearest; best = sp; }
        }

        // No enemies alive: every point ties, so pick one at random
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

    // 0 = a draw
    private byte TopTeam()
    {
        int best = 0, bestKills = -1;
        for (int i = 0; i < TeamKills.Count; i++)
        {
            if (TeamKills[i] == bestKills) best = 0;
            if (TeamKills[i] <= bestKills) continue;
            bestKills = TeamKills[i];
            best = i + 1;
        }
        return (byte)best;
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void KillRpc(ulong killer, ulong victim) => KillFeed?.Invoke(killer, victim);
}