using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// Lives on an object that stays active; only the panels are shown and hidden.
// The match keeps running while this is open, because it's online.
public class PauseMenu : MonoBehaviour
{
    // Player scripts check this to ignore input while the menu is open
    public static bool IsOpen { get; private set; }

    [SerializeField] private GameObject mainPanel;
    [SerializeField] private GameObject settingsPanel;
    [SerializeField] private Button backToGameButton;
    [SerializeField] private Button settingsButton;
    [SerializeField] private Button mainMenuButton;
    [SerializeField] private Button settingsBackButton;

    private void Awake()
    {
        IsOpen = false;
        mainPanel.SetActive(false);
        settingsPanel.SetActive(false);

        backToGameButton.onClick.AddListener(Close);
        settingsButton.onClick.AddListener(() => ShowSettings(true));
        settingsBackButton.onClick.AddListener(() => ShowSettings(false));
        mainMenuButton.onClick.AddListener(LeaveMatch);
    }

    private void OnDestroy() => IsOpen = false;

    private void Update()
    {
        if (Keyboard.current == null || !Keyboard.current.escapeKey.wasPressedThisFrame) return;

        if (!IsOpen) Open();
        else if (settingsPanel.activeSelf) ShowSettings(false);
        else Close();
    }

    private void Open()
    {
        IsOpen = true;
        ShowSettings(false);
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private void Close()
    {
        IsOpen = false;
        mainPanel.SetActive(false);
        settingsPanel.SetActive(false);
        Cursor.lockState = CursorLockMode.Locked;
    }

    private void ShowSettings(bool show)
    {
        settingsPanel.SetActive(show);
        mainPanel.SetActive(!show);
    }

    private void LeaveMatch()
    {
        if (MatchmakingManager.Instance == null) return;

        mainMenuButton.interactable = false;   // leaving takes a moment
        MatchmakingManager.Instance.LeaveToMainMenu();
    }
}
