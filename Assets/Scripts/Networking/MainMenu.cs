using UnityEngine;

public class MainMenu : MonoBehaviour
{
    [SerializeField] private GameObject mainPanel;
    [SerializeField] private GameObject settingsPanel;

    public async void OnFindMatchPressed()
    {
        // Not a scene reference: after returning to the menu, the scene's own copy has been destroyed
        await MatchmakingManager.Instance.FindMatch();
    }

    public void OnSettingsPressed() => ShowSettings(true);
    public void OnSettingsBackPressed() => ShowSettings(false);

    private void ShowSettings(bool show)
    {
        settingsPanel.SetActive(show);
        mainPanel.SetActive(!show);
    }
}
