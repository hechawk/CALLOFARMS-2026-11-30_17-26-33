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
                MaxPlayers = 4
            }.WithRelayNetwork();

            currentSession = await MultiplayerService.Instance.MatchmakeSessionAsync(
                quickJoinOptions, sessionOptions);

            Debug.Log($"Session {currentSession.Id}, host: {currentSession.IsHost}, players: {currentSession.PlayerCount}");

            if (currentSession.IsHost)
            {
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

        var points = FindObjectsByType<SpawnPoint>();
        int i = 0;
        foreach (var clientId in clientsCompleted)
        {
            Vector3 pos = points.Length > 0 ? points[i % points.Length].transform.position : Vector3.zero;
            Quaternion rot = points.Length > 0 ? points[i % points.Length].transform.rotation : Quaternion.identity;

            var loadout = loadouts.TryGetValue(clientId, out var l) ? l : default;

            var player = Instantiate(playerPrefab, pos, rot);
            var body = player.GetComponent<PlayerBody>();

            loadout = body.FillMissing(loadout);   // random parts for any slot left empty in the lobby
            body.PrepareServer(loadout);
            player.GetComponent<NetworkObject>().SpawnAsPlayerObject(clientId);
            body.loadout.Value = loadout;

            if (MatchManager.Instance != null) {
                MatchManager.Instance.ServerRegisterPlayer(clientId, player.GetComponent<Health>());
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