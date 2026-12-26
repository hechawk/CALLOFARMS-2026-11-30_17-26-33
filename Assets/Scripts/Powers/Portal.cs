using Unity.Netcode;
using UnityEngine;

// A portal on a wall or floor. Whoever walks into it comes out at its exit, somewhere else on the map. It faces along Z.
public class Portal : NetworkBehaviour
{
    [Header("At normal size")]
    [Tooltip("Metres from the middle to the edge")]
    [SerializeField] private float radius = 1.15f;
    [Tooltip("Seconds until it closes")]
    [SerializeField] private float lifetime = 8f;
    [Tooltip("How much bigger than the portal a player can be and still fit, compared to normal")]
    [SerializeField] private float squeeze = 1.3f;
    [Header("Looks")]
    [SerializeField] private Transform look;
    [Tooltip("Shown on the ground where people come out. Not a network object; Y is up.")]
    [SerializeField] private GameObject exitLook;

    private const float OpenTime = 0.35f, Depth = 0.45f;

    private readonly NetworkVariable<Vector3> exit = new();

    private SizeModifiable size;
    private Transform shownExit;
    private Collider surface;     // server only: what it's on
    private float age;

    public float Radius => radius;
    public Vector3 Exit => exit.Value;

    private void Awake() => size = GetComponent<SizeModifiable>();

    // Before spawning it
    public void ServerSetUp(Vector3 exitPoint, Collider on)
    {
        exit.Value = exitPoint;
        surface = on;
    }

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned) return;
        if (age >= lifetime || surface == null || !surface.enabled || !surface.gameObject.activeInHierarchy) { NetworkObject.Despawn(); return; }
        if (age < OpenTime) return;

        foreach (Movement player in FindObjectsByType<Movement>())
        {
            if (!player.TryGetComponent(out PlayerWarp warp) || !warp.ServerCanWarp || !Touches(warp.Body)) continue;
            if (warp.Size > size.Current.Value * squeeze) continue;   // doesn't fit
            if (!DuelArena.Separates(transform.position, exit.Value)) warp.ServerWarp(exit.Value);
        }
    }

    // Stepping on the edge isn't enough
    private bool Touches(CharacterController body)
    {
        if (!body.enabled) return false;
        Vector3 middle = transform.position, to = body.ClosestPoint(middle) - middle;
        float away = Vector3.Dot(to, transform.forward);
        return Mathf.Abs(away) < Depth && (to - transform.forward * away).magnitude < radius * size.Shown * 0.65f;
    }

    // ---------------- Every client ----------------

    public override void OnNetworkSpawn()
    {
        look.localScale = Vector3.zero;
        shownExit = Instantiate(exitLook, exit.Value, Quaternion.identity).transform;
        shownExit.localScale = Vector3.zero;
    }

    public override void OnNetworkDespawn() => RemoveExit();

    public override void OnDestroy()
    {
        RemoveExit();
        base.OnDestroy();
    }

    private void RemoveExit()
    {
        if (shownExit != null) Destroy(shownExit.gameObject);
    }

    private void Update()
    {
        if (!IsSpawned) return;
        age += Time.deltaTime;
        float open = Mathf.SmoothStep(0f, 1f, Mathf.Min(age, lifetime - age) / OpenTime);
        look.localScale = Vector3.one * open;
        if (shownExit != null) shownExit.localScale = Vector3.one * open;
    }
}
