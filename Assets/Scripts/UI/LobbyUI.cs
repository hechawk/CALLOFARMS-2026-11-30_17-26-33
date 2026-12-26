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
    [Tooltip("The host picks the game mode, the others only read it")]
    [SerializeField] private Button modeButton;
    [SerializeField] private TMP_Text modeText;
    [Tooltip("Only there in team deathmatch")]
    [SerializeField] private Button teamButton;
    [SerializeField] private TMP_Text teamText;
    [SerializeField] private PlayerLoadout lobbyLoadout;   // the Player object in the lobby scene
    [SerializeField] private BodyPartLibrary library;
    [SerializeField] private RectTransform selectionInventory;
    [SerializeField] private Button showAllButton;
    [SerializeField] private PartFilter[] filters;
    [SerializeField] private Color filterColor = new Color(0.35f, 0.35f, 0.35f);
    [SerializeField] private Color activeFilterColor = new Color(0.9f, 0.45f, 0.1f);
    [SerializeField] private RectTransform playerDropArea;  // UI rect over the player on the right
    [SerializeField] private ModularCharacter character;    // the ModularCharacter on the lobby player

    [SerializeField] private Camera characterCamera;        // the camera that shows the lobby player

    // A button that shows only one kind of part. Either arm = all arms.
    [System.Serializable]
    private struct PartFilter
    {
        public Button button;
        public BodyComponent shows;
    }

    private readonly List<DraggableSlot> slots = new();
    private ISession session;
    private NetworkManager network;
    private MatchmakingManager lobby;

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
        modeButton.interactable = session.IsHost;
        modeButton.onClick.AddListener(SwitchMode);
        teamButton.onClick.AddListener(SwitchTeam);
        lobby = MatchmakingManager.Instance;
        lobby.LobbyChanged += Refresh;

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

    private void SwitchMode() => lobby.SetMode(lobby.Mode == GameMode.FreeForAll ? GameMode.TeamDeathmatch : GameMode.FreeForAll);

    private void SwitchTeam() => lobby.PickTeam(NextTeam);

    private byte NextTeam => (byte)(lobby.TeamOf(network.LocalClientId) % Teams.Count + 1);

    private void OnChanged(string playerId) => Refresh();

    private void OnConnectionChanged(NetworkManager manager, ConnectionEventData data) => Refresh();

    // Everyone in the lobby, with the same names as the scoreboard in the match
    private void Refresh()
    {
        if (network == null || !network.IsListening) return;

        var ids = new List<ulong>(network.ConnectedClientsIds);
        ids.Sort();
        if (playerCountText != null) playerCountText.text = $"Players {ids.Count} / {session.MaxPlayers}";
        bool hasTeams = lobby.Mode == GameMode.TeamDeathmatch;
        modeText.text = hasTeams ? "Mode: Team Deathmatch" : "Mode: Free for All";
        teamButton.gameObject.SetActive(hasTeams);
        teamText.text = $"Join {Teams.Name(NextTeam)}";
        teamButton.image.color = Color.Lerp(Color.black, Teams.ColorOf(NextTeam), 0.65f);
        if (playerListText == null) return;

        var list = new StringBuilder();
        if (hasTeams)
            for (int team = 1; team <= Teams.Count; team++)
            {
                list.AppendLine($"<b>{Teams.Colored(team, Teams.Name(team).ToUpper())}</b>");
                foreach (ulong id in ids)
                    if (lobby.TeamOf(id) == team) list.AppendLine("  " + Describe(id));
            }
        else
            foreach (ulong id in ids) list.AppendLine(Describe(id));
        for (int i = ids.Count; i < session.MaxPlayers; i++) list.AppendLine("<color=#FFFFFF50>Waiting for player...</color>");
        playerListText.text = list.ToString();
    }

    private string Describe(ulong id)
    {
        bool you = id == network.LocalClientId, host = id == NetworkManager.ServerClientId;
        string name = you ? $"<b>{GameHUD.NameOf(id)}</b>" : GameHUD.NameOf(id);
        string note = you && host ? "you, host" : you ? "you" : host ? "host" : "";
        return note == "" ? name : $"{name} <color=#FFFFFF90>({note})</color>";
    }

    private void OnDestroy()
    {
        if (network != null) network.OnConnectionEvent -= OnConnectionChanged;
        if (lobby != null) lobby.LobbyChanged -= Refresh;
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
            slot.Init(bodyPart, playerDropArea, EquipPart, AddLabel((RectTransform)newSlot.transform, bodyPart.displayName), EquipHint);
            slots.Add(slot);
        }
    }

    // null = everything
    private void ShowParts(BodyComponent? only)
    {
        foreach (DraggableSlot slot in slots) slot.gameObject.SetActive(only == null || slot.Part.Fits(only.Value));
        selectionInventory.anchoredPosition = Vector2.zero;   // back to the top of the list

        showAllButton.image.color = only == null ? activeFilterColor : filterColor;
        foreach (PartFilter filter in filters) filter.button.image.color = filter.shows == only ? activeFilterColor : filterColor;
    }

    // An arm goes on the side of the player it's held over. They face us, so their right is on the left of the screen.
    private BodyComponent SlotAt(BodyPart part, Vector2 screenPoint)
    {
        if (!part.IsArm || part.twoHanded) return part.bodyComponent;
        Transform player = character.transform;
        float middle = characterCamera.WorldToScreenPoint(player.position).x;
        float right = characterCamera.WorldToScreenPoint(player.position + player.right).x;
        return (screenPoint.x - middle) * (right - middle) > 0f ? BodyComponent.RightArm : BodyComponent.LeftArm;
    }

    private string EquipHint(BodyPart part, Vector2 screenPoint) => part.IsArm && part.twoHanded ? "Both hands" : SlotAt(part, screenPoint) switch
    {
        BodyComponent.LeftArm => "Left hand",
        BodyComponent.RightArm => "Right hand",
        _ => part.displayName
    };

    private void EquipPart(BodyPart part, Vector2 screenPoint)
    {
        if (part.viewPrefab == null) return;

        BodyComponent slot = SlotAt(part, screenPoint);
        BodyPart worn = lobbyLoadout.leftArm;
        if (part.IsArm && part.twoHanded)
        {
            if (worn == null || !worn.twoHanded) { oldLeftArm = worn; oldRightArm = lobbyLoadout.rightArm; }
            Wear(part, BodyComponent.LeftArm);
            slot = BodyComponent.RightArm;
        }
        else if (part.IsArm && worn != null && worn.twoHanded)
        {
            // The other side gets back what it had before. Empty = a random one when the match starts.
            bool toRight = slot == BodyComponent.RightArm;
            BodyPart back = toRight ? oldLeftArm : oldRightArm;
            Wear(back != part ? back : toRight ? oldRightArm : oldLeftArm, toRight ? BodyComponent.LeftArm : BodyComponent.RightArm);
        }
        else if (part.IsArm)
        {
            // Already on the other side? Then the two arms swap, because nobody can have the same one twice.
            bool toRight = slot == BodyComponent.RightArm;
            BodyPart replaced = toRight ? lobbyLoadout.rightArm : lobbyLoadout.leftArm;
            BodyPart other = toRight ? lobbyLoadout.leftArm : lobbyLoadout.rightArm;
            if (other == part && replaced != part) Wear(replaced, toRight ? BodyComponent.LeftArm : BodyComponent.RightArm);
        }
        Wear(part, slot);

        if (MatchmakingManager.Instance != null)
            MatchmakingManager.Instance.SubmitLoadout(lobbyLoadout.ToLoadout(library));
    }

    private BodyPart oldLeftArm, oldRightArm;   // from before a two-handed arm

    private void Wear(BodyPart part, BodyComponent slot)
    {
        // 1. What you see in the lobby
        character.SetPart(part, slot);

        // 2. What gets sent to the host
        switch (slot)
        {
            case BodyComponent.Head:     lobbyLoadout.head = part;     break;
            case BodyComponent.Body:     lobbyLoadout.body = part;     break;
            case BodyComponent.LeftArm:  lobbyLoadout.leftArm = part;  break;
            case BodyComponent.RightArm: lobbyLoadout.rightArm = part; break;
            case BodyComponent.Legs:     lobbyLoadout.legs = part;     break;
        }
    }

    private TMP_Text AddLabel(RectTransform slot, string text)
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
        return label;
    }
}