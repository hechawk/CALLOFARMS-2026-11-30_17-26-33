using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// The closed arena of the 1v1 Gun, far away from the map. Everyone in a duel is in the same one: a second pair joins the first,
// and gives everybody more time. The last one standing wins. The server decides; the HUD reads Fighters and SecondsLeft.
public class DuelArena : NetworkBehaviour
{
    public struct Fighter : INetworkSerializable, IEquatable<Fighter>
    {
        public ulong player;       // NetworkObjectId
        public double freeAt;      // server time their countdown ends
        public bool won;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref player);
            s.SerializeValue(ref freeAt);
            s.SerializeValue(ref won);
        }

        public bool Equals(Fighter o) => player == o.player && freeAt == o.freeAt && won == o.won;
    }

    public static DuelArena Instance { get; private set; }

    [Header("Rules, in seconds")]
    [SerializeField] private float countdown = 3f;
    [Tooltip("How long a duel lasts, and how much a second pair adds")]
    [SerializeField] private float duelTime = 20f;
    [SerializeField] private float winTime = 1.5f;
    [Tooltip("Health for the winner, at normal size")]
    [SerializeField] private int winnerHeals = 50;

    [Header("Arena")]
    [Tooltip("Everything inside this counts as in the arena, around this object")]
    [SerializeField] private Bounds space;
    [Tooltip("On the floor, where fighters start")]
    [SerializeField] private Transform[] corners;
    [Tooltip("Things inside it that can be resized. They are back to normal for the next duel.")]
    [SerializeField] private SizeModifiable[] props;
    [Tooltip("The walls and floor. They can't be children of this, because then they wouldn't count as scenery.")]
    [SerializeField] private GameObject scenery;
    [SerializeField] private ParticleSystem puff;

    public readonly NetworkList<Fighter> Fighters = new();
    private readonly NetworkVariable<double> endsAt = new();

    private double Now => NetworkManager.ServerTime.Time;
    public float SecondsLeft => (float)(endsAt.Value - Now);
    public float SecondsUntilFree(in Fighter fighter) => (float)(fighter.freeAt - Now);

    public override void OnNetworkSpawn() => Instance = this;

    public override void OnNetworkDespawn()
    {
        if (Instance == this) Instance = null;
    }

    public bool Contains(Vector3 point) => space.Contains(point - transform.position);

    // One of them is in the arena and the other isn't
    public static bool Separates(Vector3 a, Vector3 b) => Instance != null && Instance.Contains(a) != Instance.Contains(b);

    public bool TryGetFighter(NetworkObject player, out Fighter fighter)
    {
        foreach (Fighter f in Fighters)
        {
            if (f.player != player.NetworkObjectId) continue;
            fighter = f;
            return true;
        }
        fighter = default;
        return false;
    }

    // ---------------- Server ----------------

    private class Guest
    {
        public PlayerDuel player;
        public ulong id;
        public Vector3 home;        // where their feet were
        public double freeAt;
        public bool waiting = true;
        public double leaveAt;      // 0 = still fighting
        public bool Fighting => leaveAt == 0;
    }

    private readonly List<Guest> guests = new();

    // Brings both of them in. False if one of them can't come.
    public bool ServerChallenge(PlayerDuel challenger, PlayerDuel challenged)
    {
        if (!IsServer || !MatchRunning || !CanCome(challenger) || !CanCome(challenged)) return false;

        bool joins = guests.Exists(g => g.Fighting);
        endsAt.Value = joins ? endsAt.Value + duelTime : Now + countdown + duelTime;
        Enter(challenger);
        Enter(challenged);
        return true;
    }

    // False if they aren't fighting
    public bool ServerGiveUp(PlayerDuel player)
    {
        Guest guest = guests.Find(g => g.player == player);
        if (guest == null || !guest.Fighting) return false;
        guest.leaveAt = Now;
        return true;
    }

    private static bool MatchRunning => MatchManager.Instance != null && MatchManager.Instance.State.Value == MatchState.Running;

    private bool CanCome(PlayerDuel player) =>
        !player.Health.IsDead && !player.Movement.Transformed && !guests.Exists(g => g.player == player);

    private void Enter(PlayerDuel player)
    {
        Movement movement = player.Movement;
        Vector3 from = player.transform.position;
        var guest = new Guest
        {
            player = player,
            id = player.Net.NetworkObjectId,
            home = from + Vector3.down * FeetBelow(movement),
            freeAt = Now + countdown
        };

        player.ServerEntered();
        movement.ServerSetWaiting(true);
        player.Health.ServerProtected = true;

        Vector3 corner = PickCorner();
        Vector3 spot = corner + Vector3.up * (FeetBelow(movement) + 0.02f);
        movement.ServerTeleport(spot);
        movement.ServerMakeRoom(spot);
        guests.Add(guest);
        Fighters.Add(new Fighter { player = guest.id, freeAt = guest.freeAt });

        Vector3 ahead = transform.position - corner;
        MovedRpc(player.Net.NetworkObject, from, spot, true, Mathf.Atan2(ahead.x, ahead.z) * Mathf.Rad2Deg);
    }

    private static float FeetBelow(Movement movement) => movement.FeetBelow * movement.transform.lossyScale.y;

    // The furthest from everyone who is already in
    private Vector3 PickCorner()
    {
        Vector3 best = default;
        float bestDistance = -1f;
        int first = UnityEngine.Random.Range(0, corners.Length);
        for (int i = 0; i < corners.Length; i++)
        {
            Vector3 corner = corners[(first + i) % corners.Length].position;
            float nearest = float.MaxValue;
            foreach (Guest g in guests)
                if (g.player != null) nearest = Mathf.Min(nearest, Vector3.Distance(corner, g.player.transform.position));
            if (nearest <= bestDistance) continue;
            bestDistance = nearest;
            best = corner;
        }
        return best;
    }

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned || guests.Count == 0 || !MatchRunning) return;

        // Whoever died respawns on the map like always
        for (int i = guests.Count - 1; i >= 0; i--)
        {
            Guest g = guests[i];
            if (g.player != null && g.player.Net.IsSpawned && !g.player.Health.IsDead) continue;
            Remove(g);
        }

        bool oneSide = true;
        Guest last = null;
        foreach (Guest g in guests)
        {
            if (g.waiting && Now >= g.freeAt) SetFree(g);
            if (!g.Fighting) continue;
            if (last != null && !PlayerTeam.Allied(last.player, g.player)) oneSide = false;
            last = g;
        }

        if (last != null && oneSide)
        {
            foreach (Guest g in guests)
                if (g.Fighting) Win(g);
        }
        else if (Now >= endsAt.Value)
            foreach (Guest g in guests)
                if (g.Fighting) g.leaveAt = Now;

        // Someone underground or flying as a missile comes back first
        for (int i = guests.Count - 1; i >= 0; i--)
            if (!guests[i].Fighting && Now >= guests[i].leaveAt && !guests[i].player.Movement.Transformed) SendHome(guests[i]);

        if (guests.Count == 0) CleanUp();
    }

    private static void SetFree(Guest g)
    {
        g.waiting = false;
        g.player.Movement.ServerSetWaiting(false);
        g.player.Health.ServerProtected = false;
    }

    private void Win(Guest winner)
    {
        if (winner.waiting) SetFree(winner);
        winner.leaveAt = Now + winTime;
        winner.player.Health.ServerProtected = true;
        winner.player.Health.ServerHeal(winnerHeals * winner.player.transform.lossyScale.y);
        for (int i = 0; i < Fighters.Count; i++)
            if (Fighters[i].player == winner.id) Fighters[i] = new Fighter { player = winner.id, freeAt = winner.freeAt, won = true };
    }

    private void SendHome(Guest g)
    {
        Movement movement = g.player.Movement;
        Vector3 from = g.player.transform.position, home = g.home + Vector3.up * FeetBelow(movement);
        g.player.ServerLetGo();
        movement.ServerTeleport(home);
        movement.ServerMakeRoom(MatchManager.Instance.ServerPickSpawn(g.player.Net.OwnerClientId));
        MovedRpc(g.player.Net.NetworkObject, from, g.player.transform.position, false, 0f);
        Remove(g);
    }

    private void Remove(Guest g)
    {
        guests.Remove(g);
        for (int i = Fighters.Count - 1; i >= 0; i--)
            if (Fighters[i].player == g.id) Fighters.RemoveAt(i);
        if (g.player == null) return;
        if (g.waiting) g.player.Movement.ServerSetWaiting(false);
        g.player.Health.ServerProtected = false;
        g.player.ServerLeft();
    }

    // Nobody could get at what they left behind, e.g. a turret. The players get it back like when it's destroyed.
    private void CleanUp()
    {
        foreach (NetworkObject thing in new List<NetworkObject>(NetworkManager.SpawnManager.SpawnedObjectsList))
            if (thing != null && thing.IsSpawned && !thing.InScenePlaced && !thing.TryGetComponent(out Movement _) && Contains(thing.transform.position))
                thing.Despawn();
        foreach (SizeModifiable prop in props) prop.ServerResetScale();
    }

    // ---------------- Every client ----------------

    private Renderer[] looks;
    private bool shown = true;

    [Rpc(SendTo.ClientsAndHost)]
    private void MovedRpc(NetworkObjectReference who, Vector3 from, Vector3 to, bool turn, float yaw)
    {
        Instantiate(puff, from, Quaternion.identity);
        Instantiate(puff, to, Quaternion.identity);
        if (turn && who.TryGet(out NetworkObject player) && player.IsOwner) player.GetComponent<PlayerLook>().LookTowards(yaw);
    }

    // It would be a strange box in the distance for everyone on the map
    private void LateUpdate()
    {
        NetworkObject mine = IsSpawned ? NetworkManager.LocalClient?.PlayerObject : null;
        bool show = mine != null && Contains(mine.transform.position);
        if (show == shown) return;
        shown = show;

        if (looks == null)
        {
            var found = new List<Renderer>(scenery.GetComponentsInChildren<Renderer>(true));
            foreach (SizeModifiable prop in props) found.AddRange(prop.GetComponentsInChildren<Renderer>(true));
            looks = found.ToArray();
        }
        foreach (Renderer r in looks) r.forceRenderingOff = !show;
    }

    private void OnDrawGizmosSelected() => Gizmos.DrawWireCube(transform.position + space.center, space.size);
}
