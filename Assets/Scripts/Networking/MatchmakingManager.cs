using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Collections;
using Unity.Netcode;
using Unity.Services.Multiplayer;
using UnityEngine;
using UnityEngine.SceneManagement;

public class MatchmakingManager : MonoBehaviour
{
    public static MatchmakingManager Instance { get; private set; }
    public ISession Session => currentSession;

    public Loadout LastLoadout { get; private set; }
    public bool HasLastLoadout { get; private set; }

    [SerializeField] private GameObject playerPrefab; // the GAME player: NetworkObject + controls + PlayerBody

    [Tooltip("How many can join a lobby. Every one of them needs a spawn point in the map.")]
    [SerializeField, Range(2, 16)] private int maxPlayers = 4;

    // The lobby as the host decided it, on every client
    public GameMode Mode { get; private set; }
    public byte TeamOf(ulong clientId) => teams.TryGetValue(clientId, out byte team) ? team : (byte)0;
    public event Action LobbyChanged;

    private readonly Dictionary<ulong, byte> teams = new();
    private const string LobbyMsg = "LobbyState", TeamMsg = "PickTeam";

    private ISession currentSession;
    private bool isSearching;
    private bool isStarting;
    private bool isReturning;
    private bool isQuitting;

    private readonly Dictionary<ulong, Loadout> loadouts = new();
    private const string LoadoutMsg = "SetLoadout";
    private const string MainMenuScene = "MainMenu";

    private void Awake()
    {
        if (Instance != null) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject); // must be a root object
    }

    private void OnApplicationQuit() => isQuitting = true;

    public async Task FindMatch()
    {
        if (isSearching || isReturning) return;

        if (!GameServices.IsReady)
        {
            Debug.LogError("Services not initialised!");
            return;
        }

        var nm = NetworkManager.Singleton;
        if (nm == null)
        {
            Debug.LogError("No NetworkManager in the scene!");
            return;
        }

        isSearching = true;
        isStarting = false;
        nm.OnClientStopped -= OnNetworkStopped;
        nm.OnClientStopped += OnNetworkStopped;

        try
        {
            var quickJoinOptions = new QuickJoinOptions
            {
                Timeout = TimeSpan.FromSeconds(5),
                CreateSession = true
            };

            var sessionOptions = new SessionOptions
            {
                MaxPlayers = maxPlayers
            }.WithRelayNetwork();

            currentSession = await MultiplayerService.Instance.MatchmakeSessionAsync(
                quickJoinOptions, sessionOptions);

            Debug.Log($"Session {currentSession.Id}, host: {currentSession.IsHost}, players: {currentSession.PlayerCount}");

            teams.Clear();
            Mode = GameMode.FreeForAll;
            if (!currentSession.IsHost) nm.CustomMessagingManager.RegisterNamedMessageHandler(LobbyMsg, OnLobbyReceived);

            if (currentSession.IsHost)
            {
                nm.CustomMessagingManager.RegisterNamedMessageHandler(TeamMsg, OnTeamPicked);
                nm.OnConnectionEvent += OnConnectionChanged;
                GiveTeams();

                NetworkManager.Singleton.CustomMessagingManager
                    .RegisterNamedMessageHandler(LoadoutMsg, OnLoadoutReceived);

                NetworkManager.Singleton.SceneManager.LoadScene("Lobby", LoadSceneMode.Single);
            }
            // Clients load nothing; Netcode syncs them to the host's scene
        }
        catch (Exception e)
        {
            Debug.LogException(e);

            // The host can pull us into the lobby before joining finishes, then disappear
            if (SceneManager.GetActiveScene().name != MainMenuScene) ReturnToMainMenu();
        }
        finally
        {
            isSearching = false;
        }
    }

    // Runs when our connection ends, e.g. because the host left
    private void OnNetworkStopped(bool wasHost)
    {
        if (isQuitting || isSearching) return;   // FindMatch handles its own failures
        ReturnToMainMenu();
    }

    // For the pause menu. If the host does this, the match ends for everyone.
    public void LeaveToMainMenu() => ReturnToMainMenu();

    private async void ReturnToMainMenu()
    {
        if (isReturning) return;
        isReturning = true;

        var oldSession = currentSession;
        var oldNetwork = NetworkManager.Singleton;
        currentSession = null;
        isStarting = false;
        loadouts.Clear();
        teams.Clear();

        try
        {
            // Let Netcode and the session finish shutting down first
            await Task.Delay(100);

            // Leave, so matchmaking can't put us back in the dead session. Don't wait forever if we're offline.
            if (oldSession != null) await Task.WhenAny(LeaveSession(oldSession), Task.Delay(3000));

            if (isQuitting) return;

            // The main menu scene has its own NetworkManager, but it only takes over if the old one is
            // already gone. Destroy isn't instant, so wait for it before loading the scene.
            if (oldNetwork != null) Destroy(oldNetwork.gameObject);
            while (oldNetwork != null) await Task.Yield();
            if (isQuitting) return;

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            SceneManager.LoadScene(MainMenuScene);
        }
        finally
        {
            isReturning = false;
        }
    }

    private static async Task LeaveSession(ISession session)
    {
        try
        {
            await session.LeaveAsync();
        }
        catch (Exception e)
        {
            Debug.LogWarning($"Couldn't leave the old session cleanly: {e.Message}");
        }
    }

    // Called from the lobby whenever the loadout changes
    public void SubmitLoadout(Loadout l)
    {

        LastLoadout = l;
        HasLastLoadout = true;

        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsListening) return;

        if (nm.IsServer)
        {
            loadouts[nm.LocalClientId] = l;
            return;
        }

        using var writer = new FastBufferWriter(64, Allocator.Temp);
        writer.WriteNetworkSerializable(l);
        nm.CustomMessagingManager.SendNamedMessage(LoadoutMsg, NetworkManager.ServerClientId, writer);
    }

    private void OnLoadoutReceived(ulong senderClientId, FastBufferReader reader)
    {
        reader.ReadNetworkSerializable(out Loadout l);
        loadouts[senderClientId] = l;
        SendLobby();   // everyone sends this when they enter the lobby, so now they're ready to hear about it
    }

    // ---------------- Game mode and teams ----------------

    // Host only
    public void SetMode(GameMode mode)
    {
        if (currentSession == null || !currentSession.IsHost || isStarting) return;
        Mode = mode;
        GiveTeams();
        SendLobby();
    }

    public void PickTeam(byte team)
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsListening || !Teams.Exists(team)) return;
        if (nm.IsServer) { SetTeam(nm.LocalClientId, team); return; }

        using var writer = new FastBufferWriter(1, Allocator.Temp);
        writer.WriteValueSafe(team);
        nm.CustomMessagingManager.SendNamedMessage(TeamMsg, NetworkManager.ServerClientId, writer);
    }

    private void OnTeamPicked(ulong senderClientId, FastBufferReader reader)
    {
        reader.ReadValueSafe(out byte team);
        SetTeam(senderClientId, team);
    }

    private void SetTeam(ulong clientId, byte team)
    {
        if (!Teams.Exists(team) || isStarting) return;
        teams[clientId] = team;
        SendLobby();
    }

    private void OnConnectionChanged(NetworkManager nm, ConnectionEventData data)
    {
        if (!nm.IsServer || nm.ShutdownInProgress) return;
        if (data.EventType == ConnectionEvent.ClientDisconnected) teams.Remove(data.ClientId);
        else if (data.EventType == ConnectionEvent.ClientConnected) GiveTeams();
        else return;
        SendLobby();
    }

    // Whoever has no team yet joins the smallest one
    private void GiveTeams()
    {
        foreach (ulong id in NetworkManager.Singleton.ConnectedClientsIds)
        {
            if (teams.ContainsKey(id)) continue;
            var sizes = new int[Teams.Count + 1];
            foreach (byte team in teams.Values) sizes[team]++;
            byte smallest = 1;
            for (byte team = 2; team <= Teams.Count; team++)
                if (sizes[team] < sizes[smallest]) smallest = team;
            teams[id] = smallest;
        }
    }

    private void SendLobby()
    {
        LobbyChanged?.Invoke();
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsServer || nm.ConnectedClientsIds.Count < 2) return;

        using var writer = new FastBufferWriter(8 + teams.Count * 9, Allocator.Temp);
        writer.WriteValueSafe((byte)Mode);
        writer.WriteValueSafe(teams.Count);
        foreach (var kv in teams)
        {
            writer.WriteValueSafe(kv.Key);
            writer.WriteValueSafe(kv.Value);
        }
        foreach (ulong id in nm.ConnectedClientsIds)
            if (id != nm.LocalClientId) nm.CustomMessagingManager.SendNamedMessage(LobbyMsg, id, writer);
    }

    private void OnLobbyReceived(ulong senderClientId, FastBufferReader reader)
    {
        reader.ReadValueSafe(out byte mode);
        reader.ReadValueSafe(out int count);
        Mode = (GameMode)mode;
        teams.Clear();
        for (int i = 0; i < count; i++)
        {
            reader.ReadValueSafe(out ulong id);
            reader.ReadValueSafe(out byte team);
            teams[id] = team;
        }
        LobbyChanged?.Invoke();
    }

    // Everyone gets a point of their own. Teams start together, far away from each other.
    private List<SpawnPoint> PlanSpawns(List<ulong> clients)
    {
        var free = new List<SpawnPoint>(FindObjectsByType<SpawnPoint>());
        var plan = new List<SpawnPoint>();
        if (free.Count == 0) return plan;

        var starts = new List<SpawnPoint>();
        if (Mode == GameMode.TeamDeathmatch)
        {
            starts.Add(free[UnityEngine.Random.Range(0, free.Count)]);
            while (starts.Count < Teams.Count) starts.Add(Furthest(free, starts));
            starts[0] = Furthest(free, starts.GetRange(1, starts.Count - 1));   // the first was only somewhere to measure from
            if (UnityEngine.Random.value < 0.5f) starts.Reverse();
        }

        var all = new List<SpawnPoint>(free);
        foreach (ulong id in clients)
        {
            if (free.Count == 0) free.AddRange(all);   // more players than points
            SpawnPoint best = free[0];
            int team = TeamOf(id);
            if (starts.Count > 0 && Teams.Exists(team))
                foreach (SpawnPoint point in free)
                    if (Apart(point, starts[team - 1]) < Apart(best, starts[team - 1])) best = point;
            free.Remove(best);
            plan.Add(best);
        }
        return plan;
    }

    private static float Apart(SpawnPoint a, SpawnPoint b) => Vector3.Distance(a.transform.position, b.transform.position);

    private static SpawnPoint Furthest(List<SpawnPoint> points, List<SpawnPoint> from)
    {
        SpawnPoint best = points[0];
        float bestDistance = -1f;
        foreach (SpawnPoint point in points)
        {
            float nearest = float.MaxValue;
            foreach (SpawnPoint other in from) nearest = Mathf.Min(nearest, Apart(point, other));
            if (nearest <= bestDistance) continue;
            bestDistance = nearest;
            best = point;
        }
        return best;
    }

    public async void StartGame()
    {
        if (isStarting || currentSession == null || !currentSession.IsHost) return;
        isStarting = true;   // a second click would spawn everyone twice

        try
        {
            var host = currentSession.AsHost();
            host.IsLocked = true; // stop new players quick-joining mid-game
            await host.SavePropertiesAsync();

            var sm = NetworkManager.Singleton.SceneManager;
            if (sm == null) return;   // disconnected while saving

            sm.OnLoadEventCompleted += OnGameSceneLoaded;
            var status = sm.LoadScene("GameScene", LoadSceneMode.Single);
            if (status == SceneEventProgressStatus.Started) return;

            sm.OnLoadEventCompleted -= OnGameSceneLoaded;
            Debug.LogError($"Couldn't load GameScene: {status}");
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }

        // Didn't start, so let the host try again
        isStarting = false;
        ReopenSession();
    }

    private void OnGameSceneLoaded(string sceneName, LoadSceneMode mode, List<ulong> clientsCompleted, List<ulong> clientsTimedOut)
    {
        if (sceneName != "GameScene") return;
        NetworkManager.Singleton.SceneManager.OnLoadEventCompleted -= OnGameSceneLoaded;
        isStarting = false;

        bool hasTeams = Mode == GameMode.TeamDeathmatch;
        if (hasTeams) GiveTeams();
        if (MatchManager.Instance != null) MatchManager.Instance.ServerSetMode(Mode);

        List<SpawnPoint> points = PlanSpawns(clientsCompleted);
        int i = 0;
        foreach (var clientId in clientsCompleted)
        {
            Vector3 pos = i < points.Count ? points[i].transform.position : Vector3.zero;
            Quaternion rot = i < points.Count ? points[i].transform.rotation : Quaternion.identity;

            var loadout = loadouts.TryGetValue(clientId, out var l) ? l : default;

            var player = Instantiate(playerPrefab, pos, rot);
            var body = player.GetComponent<PlayerBody>();

            loadout = body.FillMissing(loadout);   // random parts for any slot left empty in the lobby
            body.PrepareServer(loadout);
            player.GetComponent<NetworkObject>().SpawnAsPlayerObject(clientId);
            body.loadout.Value = loadout;
            byte team = hasTeams ? TeamOf(clientId) : (byte)0;
            player.GetComponent<PlayerTeam>().ServerSetTeam(team);

            if (MatchManager.Instance != null) {
                MatchManager.Instance.ServerRegisterPlayer(clientId, player.GetComponent<Health>(), team);
            } else {
                Debug.LogWarning("No MatchManager in GameScene");
            }
            
            i++;
        }

        if (MatchManager.Instance != null) MatchManager.Instance.ServerBeginMatch();
    }

    public async void ReopenSession()
    {
        if (currentSession == null || !currentSession.IsHost) return;

        try
        {
            var host = currentSession.AsHost();
            host.IsLocked = false;
            await host.SavePropertiesAsync();
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }
    }
}