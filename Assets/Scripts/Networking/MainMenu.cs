
using UnityEngine;

public class MainMenu : MonoBehaviour
{
    [SerializeField] private MatchmakingManager matchmaking;

    public async void OnFindMatchPressed()
    {
        await matchmaking.FindMatch();
    }
}