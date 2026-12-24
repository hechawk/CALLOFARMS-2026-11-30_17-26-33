using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;
using Unity.Services.Multiplayer;

public class LobbyUI : MonoBehaviour
{
    [SerializeField] private Button startButton;
    [SerializeField] private TMP_Text playerCountText;
    [SerializeField] private TMP_Text playerListText;
    [SerializeField] private PlayerLoadout lobbyLoadout;   // the Player object in the lobby scene
    [SerializeField] private BodyPartLibrary library;
    [SerializeField] private RectTransform selectionInventory;
    [SerializeField] private Button showAllButton;
    [SerializeField] private PartFilter[] filters;
    [SerializeField] private Color filterColor = new Color(0.35f, 0.35f, 0.35f);
    [SerializeField] private Color activeFilterColor = new Color(0.9f, 0.45f, 0.1f);
    [SerializeField] private RectTransform playerDropArea;  // UI rect over the player on the right
    [SerializeField] private ModularCharacter character;    // the ModularCharacter on the lobby player

    // A button that shows only one kind of part
    [System.Serializable]
    private struct PartFilter
    {
        public Button button;
        public BodyComponent shows;
    }

    private readonly List<DraggableSlot> slots = new();
    private ISession session;
    private NetworkManager network;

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
        showAllButton.onClick.AddListener(() => ShowParts(null));
        foreach (PartFilter filter in filters)
        {
            BodyComponent shows = filter.shows;
            filter.button.onClick.AddListener(() => ShowParts(shows));
        }
        ShowParts(null);

        session.PlayerJoined += OnChanged;
        session.PlayerHasLeft += OnChanged;
        network = NetworkManager.Singleton;
        if (network != null) network.OnConnectionEvent += OnConnectionChanged;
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

    private void OnConnectionChanged(NetworkManager manager, ConnectionEventData data) => Refresh();

    // Everyone in the lobby, with the same names as the scoreboard in the match
    private void Refresh()
    {
        if (network == null || !network.IsListening) return;

        var ids = new List<ulong>(network.ConnectedClientsIds);
        ids.Sort();
        if (playerCountText != null) playerCountText.text = $"Players {ids.Count} / {session.MaxPlayers}";
        if (playerListText == null) return;

        var list = new StringBuilder();
        foreach (ulong id in ids)
        {
            bool you = id == network.LocalClientId, host = id == NetworkManager.ServerClientId;
            string name = you ? $"<b>{GameHUD.NameOf(id)}</b>" : GameHUD.NameOf(id);
            string note = you && host ? "you, host" : you ? "you" : host ? "host" : "";
            list.AppendLine(note == "" ? name : $"{name} <color=#FFFFFF90>({note})</color>");
        }
        for (int i = ids.Count; i < session.MaxPlayers; i++) list.AppendLine("<color=#FFFFFF50>Waiting for player...</color>");
        playerListText.text = list.ToString();
    }

    private void OnDestroy()
    {
        if (network != null) network.OnConnectionEvent -= OnConnectionChanged;
        if (session == null) return;
        session.PlayerJoined -= OnChanged;
        session.PlayerHasLeft -= OnChanged;
    }

    private void ListBodyParts() {
        int i = 0;
        foreach (BodyPart bodyPart in library.parts) {
            GameObject newSlot = new GameObject($"Slot{i + 1}", typeof(RectTransform), typeof(Image));
            newSlot.transform.SetParent(selectionInventory, false);
            var image = newSlot.GetComponent<Image>();
            image.sprite = bodyPart.icon;
            image.preserveAspect = true;
            var slot = newSlot.AddComponent<DraggableSlot>();
            slot.Init(bodyPart, playerDropArea, EquipPart);
            slots.Add(slot);
            AddLabel((RectTransform)newSlot.transform, bodyPart.displayName);
        }
    }

    // null = everything
    private void ShowParts(BodyComponent? only)
    {
        foreach (DraggableSlot slot in slots) slot.gameObject.SetActive(only == null || slot.Part.bodyComponent == only);
        selectionInventory.anchoredPosition = Vector2.zero;   // back to the top of the list

        showAllButton.image.color = only == null ? activeFilterColor : filterColor;
        foreach (PartFilter filter in filters) filter.button.image.color = filter.shows == only ? activeFilterColor : filterColor;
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