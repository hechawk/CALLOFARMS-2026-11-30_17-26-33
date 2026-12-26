using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;

// What a Magnet Arm has pulled out of this player's hands. The server decides; every client shows it flying to the magnet and back.
[DefaultExecutionOrder(1000)]   // after the animations have moved the hands
public class PlayerDisarm : NetworkBehaviour
{
    private struct State : INetworkSerializable, IEquatable<State>
    {
        public byte hands;                  // 1 = left, 2 = right, 3 = both
        public NetworkObjectReference thief;
        public byte thiefHand;
        public double returnsAt;            // server time

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref hands);
            s.SerializeValue(ref thief);
            s.SerializeValue(ref thiefHand);
            s.SerializeValue(ref returnsAt);
        }

        public bool Equals(State o) => hands == o.hands && thief.Equals(o.thief) && thiefHand == o.thiefHand && returnsAt == o.returnsAt;
    }

    [Tooltip("Seconds an item takes to fly over, and to fly back")]
    [SerializeField] private float flyTime = 0.3f;

    private readonly NetworkVariable<State> state = new();

    private PlayerHeldItems items;
    private PlayerGuns guns;
    private PowerBeams beams;
    private PowerController powers;
    private Movement movement;
    private Health health;

    // Server only
    private Health thiefHealth;
    private Movement thiefMovement;

    // Every client
    private readonly Transform[] flying = new Transform[2];
    private readonly bool[] shown = new bool[2];
    private readonly float[] takenAt = new float[2];
    private PowerBeams magnet;

    // Nothing on this arm works while its item is gone
    public bool IsTaken(int hand) => (state.Value.hands & (1 << hand)) != 0;

    private void Awake()
    {
        items = GetComponent<PlayerHeldItems>();
        guns = GetComponent<PlayerGuns>();
        beams = GetComponent<PowerBeams>();
        powers = GetComponent<PowerController>();
        movement = GetComponent<Movement>();
        health = GetComponent<Health>();
    }

    private Transform InHand(int hand)
    {
        Transform item = items.InHand(hand);
        return item != null ? item : guns.InHand(hand);
    }

    // ---------------- Server ----------------

    // False if there was nothing in their hands to take
    public bool ServerTake(PlayerNetwork thief, int thiefHand, float seconds)
    {
        if (!IsServer || state.Value.hands != 0 || health.IsDead || movement.Transformed) return false;
        GetComponent<PlayerDisguise>().ServerReveal();   // so it's their own things that are taken

        byte hands = 0;
        for (int hand = 0; hand < 2; hand++)
            if (InHand(hand) != null) hands |= (byte)(1 << hand);
        if (hands == 0) return false;

        thiefHealth = thief.GetComponent<Health>();
        thiefMovement = thief.GetComponent<Movement>();
        state.Value = new State
        {
            hands = hands,
            thief = thief.NetworkObject,
            thiefHand = (byte)thiefHand,
            returnsAt = NetworkManager.ServerTime.Time + seconds
        };
        ShowBlocked(hands, seconds);
        return true;
    }

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned || state.Value.hands == 0) return;

        bool thiefGone = thiefHealth == null || thiefHealth.IsDead || thiefMovement.Transformed;
        bool timeUp = NetworkManager.ServerTime.Time >= state.Value.returnsAt;
        if (!timeUp && !thiefGone && !health.IsDead) return;

        byte hands = state.Value.hands;
        state.Value = default;
        if (!timeUp) ShowBlocked(hands, 0f);
    }

    private void ShowBlocked(byte hands, float seconds)
    {
        for (int hand = 0; hand < 2; hand++)
            if ((hands & (1 << hand)) != 0) powers.ServerShowBlocked(hand, seconds);
    }

    // ---------------- Every client ----------------

    private void LateUpdate()
    {
        if (!IsSpawned) return;
        for (int hand = 0; hand < 2; hand++)
        {
            bool taken = IsTaken(hand);
            if (taken && !shown[hand]) Take(hand);
            else if (!taken && shown[hand]) GiveBack(hand);
            if (flying[hand] != null) Fly(hand);
        }
    }

    private void Take(int hand)
    {
        Transform item = InHand(hand);
        if (item == null) return;   // still loading, so try again next frame

        magnet = state.Value.thief.TryGet(out NetworkObject thief) ? thief.GetComponent<PowerBeams>() : null;
        flying[hand] = Copy(item);
        takenAt[hand] = Time.time;
        shown[hand] = true;
        items.SetTaken(hand, true);
        guns.SetTaken(hand, true);
    }

    private void GiveBack(int hand)
    {
        shown[hand] = false;
        if (flying[hand] != null) Destroy(flying[hand].gameObject);
        items.SetTaken(hand, false);
        guns.SetTaken(hand, false);
    }

    // A loose copy, because the real one belongs to the hand and may be hidden from its owner
    private static Transform Copy(Transform item)
    {
        Transform copy = Instantiate(item.gameObject, item.position, item.rotation).transform;
        copy.localScale = item.lossyScale;
        copy.gameObject.SetActive(true);
        foreach (Renderer r in copy.GetComponentsInChildren<Renderer>(true))
        {
            r.gameObject.layer = 0;
            r.shadowCastingMode = ShadowCastingMode.On;
            r.forceRenderingOff = false;
        }
        return copy;
    }

    private void Fly(int hand)
    {
        Vector3 home = beams.HandPosition(hand), away = home;
        Quaternion rotation = transform.rotation;
        if (magnet != null)
        {
            // Stuck together in front of the magnet's palm, each at its own angle
            Transform thief = magnet.transform;
            int spot = (int)(NetworkObjectId % 3) * 2 + hand;
            Vector3 around = Quaternion.AngleAxis(spot * 60f, Vector3.forward) * Vector3.up;
            away = magnet.FloatPosition(state.Value.thiefHand) + thief.rotation * around * (0.12f * thief.lossyScale.x);
            rotation = thief.rotation * Quaternion.AngleAxis(spot * 60f, Vector3.forward);
        }

        float untilBack = (float)(state.Value.returnsAt - NetworkManager.ServerTime.Time);
        float t = Mathf.SmoothStep(0f, 1f, Mathf.Min(Time.time - takenAt[hand], untilBack) / flyTime);
        flying[hand].SetPositionAndRotation(
            Vector3.Lerp(home, away, t) + Vector3.up * (Mathf.Sin(t * Mathf.PI) * 0.6f),
            rotation * Quaternion.AngleAxis((1f - t) * 540f, Vector3.right));
    }

    public override void OnNetworkDespawn()
    {
        foreach (Transform item in flying)
            if (item != null) Destroy(item.gameObject);
    }
}
