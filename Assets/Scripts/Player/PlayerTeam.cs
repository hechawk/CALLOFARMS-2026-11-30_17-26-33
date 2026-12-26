using System.Collections.Generic;
using TMPro;
using Unity.Netcode;
using UnityEngine;

// Whose side a player is on. Everyone has one: their team's, or their own without teams.
// Team-Builder puts an enemy on the user's side for a while. Powers only need to ask Allied or IsFriendly.
[DefaultExecutionOrder(1000)]   // after the animations have moved the body
public class PlayerTeam : NetworkBehaviour
{
    [Tooltip("Drawn over someone in an alliance with you, also through walls")]
    [SerializeField] private Material allyMaterial;
    [Tooltip("Where an ally disappears and appears when they're called")]
    [SerializeField] private GameObject puff;
    [Tooltip("Name above everyone on your side")]
    [SerializeField] private TMP_Text nameTag;
    [Tooltip("Metres above their middle, at normal size")]
    [SerializeField] private float tagHeight = 1.35f;

    private static readonly List<PlayerTeam> all = new();

    private readonly NetworkVariable<byte> team = new();        // 0 = none
    private readonly NetworkVariable<ulong> joined = new();     // whose side they were put on, as a NetworkObjectId. 0 = nobody's
    private readonly NetworkVariable<double> joinedUntil = new();

    private PlayerNetwork net;
    private Health health;
    private PowerController powers;
    private PlayerAds ads;

    // Server only: the one this player put on their side
    private PlayerTeam ally;
    private int allySlot;

    // The player themselves
    private SeeThroughCopy outline;
    private PlayerTeam outlined;

    // The team they were given for the match, 0 = none
    public byte Team => team.Value;

    // The team they fight for right now, 0 = none
    public byte FightsFor => Side > 0 ? (byte)Side : (byte)0;

    // The same number = the same side. Above 0 it's a team.
    public long Side
    {
        get
        {
            PlayerTeam leader = this;
            for (int i = 0; i < 16 && leader.joined.Value != 0; i++)
            {
                PlayerTeam next = Find(leader.joined.Value);
                if (next == null) break;
                leader = next;
            }
            return leader.team.Value != 0 ? leader.team.Value : -(long)leader.NetworkObjectId;
        }
    }

    // Who they're in an alliance with, whoever of the two started it. Null = nobody. Works on every client.
    public PlayerTeam Partner
    {
        get
        {
            if (joined.Value != 0) return Find(joined.Value);
            foreach (PlayerTeam other in all)
                if (other.joined.Value == NetworkObjectId) return other;
            return null;
        }
    }

    public bool WasJoined => joined.Value != 0;

    public float AllianceSecondsLeft
    {
        get
        {
            PlayerTeam partner = Partner;
            if (partner == null) return 0f;
            double until = joined.Value != 0 ? joinedUntil.Value : partner.joinedUntil.Value;
            return Mathf.Max(0f, (float)(until - NetworkManager.ServerTime.Time));
        }
    }

    // ---------------- Who is on whose side ----------------

    // Two different players on the same side
    public static bool Allied(Component a, Component b)
    {
        if (a == null || b == null || !a.TryGetComponent(out PlayerTeam x) || !b.TryGetComponent(out PlayerTeam y)) return false;
        return x != y && x.IsSpawned && y.IsSpawned && x.Side == y.Side;
    }

    public static bool Allied(ulong clientId, Component b) => Allied(Of(clientId), b);

    // An attack by this client does nothing to them, or to something of theirs
    public static bool IsFriendly(ulong attackerClientId, Component victim) =>
        (MatchManager.Instance == null || !MatchManager.Instance.FriendlyFire) && Allied(attackerClientId, victim);

    public static PlayerTeam Of(ulong clientId)
    {
        foreach (PlayerTeam player in all)
            if (player.OwnerClientId == clientId && player.NetworkObject.IsPlayerObject) return player;
        return null;
    }

    private static PlayerTeam Find(ulong networkObjectId)
    {
        foreach (PlayerTeam player in all)
            if (player.NetworkObjectId == networkObjectId) return player;
        return null;
    }

    // ---------------- Setup ----------------

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        health = GetComponent<Health>();
        powers = GetComponent<PowerController>();
        ads = GetComponent<PlayerAds>();
        nameTag.gameObject.SetActive(false);
        nameTag.transform.SetParent(null);   // not part of the body, so a disguise doesn't copy it
    }

    public override void OnNetworkSpawn() => all.Add(this);

    public override void OnNetworkDespawn()
    {
        all.Remove(this);
        ShowOutline(null);
        if (nameTag != null) nameTag.gameObject.SetActive(false);
    }

    public override void OnDestroy()
    {
        all.Remove(this);
        outline?.Destroy();
        if (nameTag != null) Destroy(nameTag.gameObject);
        base.OnDestroy();
    }

    // ---------------- Server ----------------

    public void ServerSetTeam(byte value)
    {
        if (IsServer) team.Value = value;
    }

    public bool ServerHasAlly => ally != null;

    // The power's cooldown starts when it's over
    public void ServerMakeAlly(PlayerTeam enemy, float seconds, int slot)
    {
        if (!IsServer || ally != null || enemy == this || enemy.Side == Side) return;
        ally = enemy;
        allySlot = slot;
        enemy.joinedUntil.Value = NetworkManager.ServerTime.Time + seconds;
        enemy.joined.Value = NetworkObjectId;
    }

    // Ends an alliance they're in, whoever started it
    public void ServerEndAlliance()
    {
        if (!IsServer) return;
        joined.Value = 0;
        if (ally != null && ally.joined.Value == NetworkObjectId) ally.joined.Value = 0;
    }

    // Who a player can bring to them: their ally, otherwise the teammate nearest to where they look. Works on every client.
    public PlayerTeam FindCallable(float range, Vector3 aim)
    {
        PlayerTeam partner = Partner;
        if (partner != null && partner.Side == Side && CanCome(partner, range)) return partner;

        PlayerTeam best = null;
        float bestAngle = float.MaxValue;
        foreach (PlayerTeam other in all)
        {
            if (other == this || other.Side != Side || !CanCome(other, range)) continue;
            float angle = Vector3.Angle(aim, other.transform.position - transform.position);
            if (angle >= bestAngle) continue;
            bestAngle = angle;
            best = other;
        }
        return best;
    }

    private bool CanCome(PlayerTeam other, float range) =>
        !other.health.IsDead && Vector3.Distance(other.transform.position, transform.position) <= range && !DuelArena.Separates(other.transform.position, transform.position) &&
        other.TryGetComponent(out Movement movement) && movement.CanAct && !movement.Waiting;

    public void ServerShowCalled(Vector3 from, Vector3 to) => CalledRpc(from, to);

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned) return;

        if (joined.Value != 0)
        {
            PlayerTeam leader = Find(joined.Value);
            if (leader == null || leader.health.IsDead || health.IsDead || NetworkManager.ServerTime.Time >= joinedUntil.Value) joined.Value = 0;
        }

        // Over, they left, or someone else took them
        if (ally is not null && (ally == null || !ally.IsSpawned || ally.joined.Value != NetworkObjectId))
        {
            ally = null;
            powers.ServerStartCooldown(allySlot);
        }
    }

    // ---------------- Every client ----------------

    [Rpc(SendTo.ClientsAndHost)]
    private void CalledRpc(Vector3 from, Vector3 to)
    {
        Instantiate(puff, from, Quaternion.identity);
        Instantiate(puff, to, Quaternion.identity);
    }

    private void LateUpdate()
    {
        if (!IsSpawned) return;
        if (IsOwner && NetworkObject.IsPlayerObject)
        {
            PlayerTeam partner = Partner;
            ShowOutline(partner != null && partner.Side == Side && !partner.health.IsDead && !ads.IsJammed ? partner : null);
            outline?.Follow();
        }
        UpdateTag();
    }

    private void ShowOutline(PlayerTeam who)
    {
        if (who == outlined && (who is null || who != null)) return;
        outline?.Destroy();
        outlined = who;
        outline = who != null ? new SeeThroughCopy(who.gameObject, allyMaterial) : null;
    }

    private void UpdateTag()
    {
        if (nameTag == null) return;   // the scene is being left
        NetworkObject viewer = NetworkManager.LocalClient?.PlayerObject;
        bool show = viewer != null && !health.IsDead && Allied(viewer, this) && !viewer.GetComponent<PlayerAds>().IsJammed;
        Camera cam = show ? viewer.GetComponent<PlayerLook>().Camera : null;
        show = cam != null;
        if (nameTag.gameObject.activeSelf != show) nameTag.gameObject.SetActive(show);
        if (!show) return;

        string text = GameHUD.NameOf(OwnerClientId);
        if (nameTag.text != text) nameTag.text = text;
        nameTag.color = Teams.ColorOf(FightsFor);

        // The same size on the screen from everywhere
        Vector3 at = transform.position + Vector3.up * (tagHeight * transform.lossyScale.y);
        float distance = Mathf.Max(2f, Vector3.Distance(cam.transform.position, at));
        nameTag.transform.SetPositionAndRotation(at + Vector3.up * (0.012f * distance), cam.transform.rotation);
        nameTag.transform.localScale = Vector3.one * (0.055f * distance * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad));
    }
}
