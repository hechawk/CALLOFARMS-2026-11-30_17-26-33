using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// How fast time goes for something: 1 = normal, less = slowed by a Slow-Beam, 0 = stopped.
// The server decides; whatever moves multiplies its time by Pace. Every client shows it.
[DefaultExecutionOrder(-50)]   // so everything sees this step's pace
public class Tempo : NetworkBehaviour
{
    [Tooltip("Optional, freeze while time is stopped")]
    [SerializeField] private Animator[] animators;
    [Tooltip("Particles around it while it's slowed")]
    [SerializeField] private ParticleSystem lookPrefab;
    [SerializeField] private Vector3 lookCentre;
    [SerializeField] private float lookSize = 1f;

    public static readonly List<Tempo> All = new();

    private readonly NetworkVariable<byte> percent = new(100);

    // Server only
    private Health health;       // optional
    private float slowed = 1f, recoverTime = 1f;
    private float recoverAt, stoppedUntil;

    private ParticleSystem look;
    private float lookRate;
    private bool frozen;

    public float Pace => percent.Value / 100f;
    public bool Stopped => percent.Value == 0;

    private void Awake() => health = GetComponent<Health>();

    // ---------------- Server ----------------

    // Call it again and again, e.g. from a beam. Never slower than slowest.
    public void ServerSlow(float amount, float slowest, float recoverDelay, float recoverSeconds)
    {
        if (!IsServer || !IsSpawned) return;
        slowed = Mathf.Min(slowed, Mathf.Max(slowest, slowed - amount));
        recoverAt = Time.time + recoverDelay;
        recoverTime = recoverSeconds;
        Refresh();
    }

    public void ServerStop(float seconds)
    {
        if (!IsServer || !IsSpawned || (health != null && health.IsDead)) return;
        stoppedUntil = Mathf.Max(stoppedUntil, Time.time + seconds);
        Refresh();
    }

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned || percent.Value == 100) return;
        if (health != null && health.IsDead) { slowed = 1f; stoppedUntil = 0f; }
        if (Time.time >= recoverAt && Time.time >= stoppedUntil) slowed = Mathf.Min(1f, slowed + Time.fixedDeltaTime / recoverTime);
        Refresh();
    }

    // In steps of 5%, so it isn't sent all the time
    private void Refresh() => percent.Value = Time.time < stoppedUntil ? (byte)0 : (byte)(Mathf.Max(1, Mathf.RoundToInt(slowed * 20f)) * 5);

    // ---------------- Every client ----------------

    public override void OnNetworkSpawn() => All.Add(this);

    public override void OnNetworkDespawn() => All.Remove(this);

    private void Update()
    {
        if (!IsSpawned) return;
        if (Stopped != frozen)
        {
            frozen = Stopped;
            foreach (Animator animator in animators) animator.speed = frozen ? 0f : 1f;
        }

        // Your own screen gets a colour instead, see GameHUD
        if (lookPrefab == null || (percent.Value == 100 && look == null) || (NetworkObject.IsPlayerObject && IsOwner)) return;
        if (look == null)
        {
            look = Instantiate(lookPrefab, transform);
            look.transform.localPosition = lookCentre;
            look.transform.localScale = Vector3.one * lookSize;
            lookRate = look.emission.rateOverTimeMultiplier;
        }
        ParticleSystem.EmissionModule emission = look.emission;
        emission.rateOverTimeMultiplier = lookRate * (1f - Pace);
        ParticleSystem.MainModule main = look.main;
        main.simulationSpeed = Mathf.Max(0.05f, Pace);
    }
}
