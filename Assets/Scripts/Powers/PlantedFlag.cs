using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// A White Flag stuck in the ground. While it stands, the player who planted it and their allies can't be hurt near it.
// Enemies can shoot it down.
public class PlantedFlag : NetworkBehaviour, IDamageable, ISizeChangeable, ICopyable
{
    [Header("At normal size. A bigger flag has more of all but the time")]
    [Tooltip("Metres around it")]
    [SerializeField] private float radius = 4f;
    [SerializeField] private float strength = 150f;
    [Tooltip("Seconds until it's gone by itself")]
    [SerializeField] private float lifetime = 8f;
    [Header("Looks")]
    [Tooltip("Swings a little in the wind")]
    [SerializeField] private Transform look;
    [Tooltip("Shows how far it reaches")]
    [SerializeField] private LineRenderer ring;
    [SerializeField] private ParticleSystem debris;

    private static readonly List<PlantedFlag> all = new();

    private readonly NetworkVariable<float> size = new(1f);
    private readonly Footing footing = new();
    private SmoothSize shown;
    private PlayerFlag owner;     // server only
    private float health = 1f;    // server only: 1 = full, so it keeps the same share when its size changes
    private float age;

    private const int RingPoints = 72;

    // Server only
    public float ServerHealth => health * strength * size.Value;

    // Server only: someone on the side of the player who planted one, standing close enough
    public static bool Protects(PlayerFlag player)
    {
        foreach (PlantedFlag flag in all)
        {
            if (flag.owner == null || (flag.owner != player && !PlayerTeam.Allied(flag.owner, player))) continue;
            Vector3 to = player.transform.position - flag.transform.position;
            float reach = flag.radius * flag.size.Value;
            if (Mathf.Abs(to.y) <= reach && new Vector2(to.x, to.z).magnitude <= reach) return true;
        }
        return false;
    }

    public void ServerSetUp(PlayerFlag player, float startSize)
    {
        owner = player;
        size.Value = startSize;
    }

    public string CopyName => "white flag";

    public CopyRecipe ServerCopy()
    {
        NetworkObject prefab = Copies.PrefabOf(NetworkObject);
        float was = size.Value;
        return (by, ground, facing) => Copies.Spawn(prefab, by, ground, facing, o => o.GetComponent<PlantedFlag>().ServerSetUp(by.GetComponent<PlayerFlag>(), was));
    }

    public bool ServerTakeDamage(in DamageInfo info)
    {
        if (!IsServer || !IsSpawned || health <= 0f || info.amount <= 0 || owner == null) return false;
        if (info.attackerClientId == owner.OwnerClientId && owner.NetworkObject.IsPlayerObject) return false;
        if (PlayerTeam.IsFriendly(info.attackerClientId, owner)) return false;

        health -= info.amount / (strength * size.Value);
        if (health > 0.001f) return true;   // rounding
        BreakRpc();
        NetworkObject.Despawn();
        return true;
    }

    public void ServerChangeScale(in SizeInfo info)
    {
        if (IsServer) size.Value = info.Apply(size.Value);
    }

    private void FixedUpdate()
    {
        if (!IsSpawned) return;
        footing.Step(transform, 0.3f, 0.05f, false);   // every client works this out by itself, from the same buildings
        if (!IsServer) return;
        age += Time.fixedDeltaTime;
        if (age >= lifetime || transform.position.y < -40f) NetworkObject.Despawn();
    }

    // ---------------- Every client ----------------

    public override void OnNetworkSpawn()
    {
        all.Add(this);
        shown.Set(size.Value * 0.3f);   // shoots up out of the ground
        var points = new Vector3[RingPoints];
        for (int i = 0; i < RingPoints; i++) points[i] = Quaternion.Euler(0f, i * 360f / RingPoints, 0f) * Vector3.forward * radius;
        ring.positionCount = RingPoints;
        ring.SetPositions(points);
        Show();
    }

    public override void OnNetworkDespawn() => all.Remove(this);

    private void Update()
    {
        if (!IsSpawned) return;
        if (shown.MoveTowards(size.Value)) Show();
        look.localRotation = Quaternion.Euler(0f, Mathf.Sin(Time.time * 1.7f) * 9f + Mathf.Sin(Time.time * 4.1f) * 3f, 0f);
    }

    private void Show() => transform.localScale = Vector3.one * shown.Shown;

    [Rpc(SendTo.ClientsAndHost)]
    private void BreakRpc()
    {
        foreach (MeshRenderer part in look.GetComponentsInChildren<MeshRenderer>()) Debris.Spawn(debris, part, Color.white);
    }
}
