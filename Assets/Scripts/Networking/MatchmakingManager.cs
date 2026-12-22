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

    private readonly Dictionary<ulong, Loadout> loadouts = new();
    private const string LoadoutMsg = "SetLoadout";

    private void Awake()
    {
        if (Instance != null) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject); // must be a root object
    }

    public async Task FindMatch()
    {
        if (isSearching) return;

        if (!GameServices.IsReady)
        {
            Debug.LogError("Services not initialised!");
            return;
        }

        isSearching = true;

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
        }
        finally
        {
            isSearching = false;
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
        if (currentSession == null || !currentSession.IsHost) return;

        var host = currentSession.AsHost();
        host.IsLocked = true; // stop new players quick-joining mid-game
        await host.SavePropertiesAsync();

        var sm = NetworkManager.Singleton.SceneManager;
        sm.OnLoadEventCompleted += OnGameSceneLoaded;
        sm.LoadScene("GameScene", LoadSceneMode.Single);
    }

    private void OnGameSceneLoaded(string sceneName, LoadSceneMode mode, List<ulong> clientsCompleted, List<ulong> clientsTimedOut)
    {
        if (sceneName != "GameScene") return;
        NetworkManager.Singleton.SceneManager.OnLoadEventCompleted -= OnGameSceneLoaded;

        var points = FindObjectsByType<SpawnPoint>();
        int i = 0;
        foreach (var clientId in clientsCompleted)
        {
            Vector3 pos = points.Length > 0 ? points[i % points.Length].transform.position : Vector3.zero;
            Quaternion rot = points.Length > 0 ? points[i % points.Length].transform.rotation : Quaternion.identity;

            var loadout = loadouts.TryGetValue(clientId, out var l) ? l : default;

            var player = Instantiate(playerPrefab, pos, rot);
            var body = player.GetComponent<PlayerBody>();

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