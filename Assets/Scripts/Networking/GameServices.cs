
using UnityEngine;
using Unity.Services.Core;
using Unity.Services.Authentication;
using System;
using System.Threading.Tasks;

public class GameServices : MonoBehaviour
{
    public static bool IsReady { get; private set; }

    private static GameServices instance;

    private async void Awake()
    {
        // Coming back to the main menu loads a second copy
        if (instance != null) { Destroy(gameObject); return; }
        instance = this;

        DontDestroyOnLoad(gameObject);

        await Initialise();
    }

    private async Task Initialise()
    {
        try
        {
            await UnityServices.InitializeAsync();

            await AuthenticationService.Instance
                .SignInAnonymouslyAsync();

            IsReady = true;

            Debug.Log("Player authenticated!");
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }
    }
}
