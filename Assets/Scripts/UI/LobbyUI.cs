using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Unity.Services.Multiplayer;

public class LobbyUI : MonoBehaviour
{
    [SerializeField] private Button startButton;
    [SerializeField] private TMP_Text playerCountText;
    [SerializeField] private PlayerLoadout lobbyLoadout;   // the Player object in the lobby scene
    [SerializeField] private BodyPartLibrary library;
    [SerializeField] private RectTransform selectionInventory;
    [SerializeField] private RectTransform playerDropArea;  // UI rect over the player on the right
    [SerializeField] private ModularCharacter character;    // the ModularCharacter on the lobby player

    private ISession session;

    private void Awake()
    {
        var m = MatchmakingManager.Instance;
        if (m != null && m.HasLastLoadout) lobbyLoadout.SetParts(m.LastLoadout, library);
    }

    private async void Start()
    {
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        startButton.gameObject.SetActive(false);

        // A client can reach this scene before its MatchmakeSessionAsync call has returned
        while (MatchmakingManager.Instance == null || MatchmakingManager.Instance.Session == null)
        {
            await Task.Yield();
            if (this == null) return;   // left the lobby while waiting
        }

        session = MatchmakingManager.Instance.Session;

        startButton.gameObject.SetActive(session.IsHost);
        startButton.onClick.AddListener(OnStartClicked);

        ListBodyParts();

        session.PlayerJoined += OnChanged;
        session.PlayerHasLeft += OnChanged;
        Refresh();

        SubmitLoadout(); // so the host has something for everyone, even if they never change a part
    }

    // Call this from your loadout UI every time the player changes a part
    public void SubmitLoadout()
    {
        MatchmakingManager.Instance.SubmitLoadout(lobbyLoadout.ToLoadout(library));
    }

    private void OnStartClicked()
    {
        SubmitLoadout(); // the host's final loadout
        MatchmakingManager.Instance.StartGame();
    }

    private void OnChanged(string playerId) => Refresh();

    private void Refresh()
    {
        // playerCountText.text = $"Players: {session.PlayerCount} / {session.MaxPlayers}";
    }

    private void OnDestroy()
    {
        if (session == null) return;
        session.PlayerJoined -= OnChanged;
        session.PlayerHasLeft -= OnChanged;
    }

    private void ListBodyParts() {
        int i = 0;
        foreach (BodyPart bodyPart in library.parts) {
            GameObject newSlot = new GameObject($"Slot{i + 1}", typeof(RectTransform), typeof(Image));
            newSlot.transform.SetParent(selectionInventory, false);
            newSlot.GetComponent<Image>().sprite = bodyPart.icon;
            newSlot.AddComponent<DraggableSlot>().Init(bodyPart, playerDropArea, EquipPart);
            AddLabel((RectTransform)newSlot.transform, bodyPart.displayName);
        }
    }

    private void EquipPart(BodyPart part)
    {
        if (part.viewPrefab == null) return;

        // 1. What you see in the lobby
        character.SetPart(part);

        // 2. What gets sent to the host
        switch (part.bodyComponent)
        {
            case BodyComponent.Head:     lobbyLoadout.head = part;     break;
            case BodyComponent.Body:     lobbyLoadout.body = part;     break;
            case BodyComponent.LeftArm:  lobbyLoadout.leftArm = part;  break;
            case BodyComponent.RightArm: lobbyLoadout.rightArm = part; break;
            case BodyComponent.Legs:     lobbyLoadout.legs = part;     break;
        }

        if (MatchmakingManager.Instance != null)
            MatchmakingManager.Instance.SubmitLoadout(lobbyLoadout.ToLoadout(library));
    }

    private void AddLabel(RectTransform slot, string text)
    {
        var go = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        var rect = (RectTransform)go.transform;
        rect.SetParent(slot, false);

        // Hangs below the bottom-centre of the slot
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.sizeDelta = new Vector2(slot.rect.width, 30f);
        rect.anchoredPosition = new Vector2(0f, -4f);

        var label = go.GetComponent<TextMeshProUGUI>();
        label.text = text;
        label.fontSize = 18;
        label.alignment = TextAlignmentOptions.Top;   // centred horizontally
        label.overflowMode = TextOverflowModes.Ellipsis;
        label.raycastTarget = false;                   // so it doesn't block the slot's drag
    }
}