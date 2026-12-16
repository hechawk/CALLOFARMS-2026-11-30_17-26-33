
using UnityEngine;
using Unity.Services.Multiplayer;
using Unity.Netcode;
using UnityEngine.SceneManagement;
using System;
using System.Threading.Tasks;
using Unity.Services.Authentication;

public class MatchmakingManager : MonoBehaviour
{
    private ISession currentSession;
    private bool isSearching;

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
            Debug.Log("Searching for an available match...");

            var quickJoinOptions = new QuickJoinOptions
            {
                Timeout = TimeSpan.FromSeconds(3),
                CreateSession = true
            };

            var sessionOptions = new SessionOptions
            {
                MaxPlayers = 4
            }.WithRelayNetwork();

            currentSession =
                await MultiplayerService.Instance.MatchmakeSessionAsync(
                    quickJoinOptions,
                    sessionOptions
                );

            Debug.Log("Player ID: " + AuthenticationService.Instance.PlayerId);
            Debug.Log("MATCH FOUND OR CREATED!");
            Debug.Log("Session ID: " + currentSession.Id);
            Debug.Log("Is Host: " + currentSession.IsHost);
            Debug.Log("Player Count: " + currentSession.PlayerCount);

            if (currentSession.IsHost)
            {
                Debug.Log("I am the host. Loading GameScene...");

                NetworkManager.Singleton.SceneManager.LoadScene(
                    "GameScene",
                    LoadSceneMode.Single
                );
            }
            else
            {
                Debug.Log("I joined an existing game!");
            }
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
}