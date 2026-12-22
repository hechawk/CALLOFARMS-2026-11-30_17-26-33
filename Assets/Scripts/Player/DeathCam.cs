using Unity.Netcode;
using UnityEngine;

[DefaultExecutionOrder(1000)]   // run after PlayerLook and CameraJuice so they can't fight it
public class DeathCam : MonoBehaviour
{
    [SerializeField] private Health health;
    [SerializeField] private Camera cam;          // the same camera PlayerLook uses
    [SerializeField] private float turnSpeed = 8f;
    [SerializeField] private float targetHeight = 1.5f;   // aim at the killer's chest/head, not their feet

    private NetworkObject self;
    private bool subscribed;
    private bool active;
    private Vector3 frozenPosition;
    private Quaternion currentRotation;
    private Vector3 savedLocalPosition;
    private Quaternion savedLocalRotation;
    private Transform killer;

    private void Awake()
    {
        self = GetComponent<NetworkObject>();
    }

    private void OnEnable()
    {
        health.Changed += OnHealthChanged;
    }

    private void OnDisable()
    {
        health.Changed -= OnHealthChanged;
        if (subscribed && MatchManager.Instance != null)
            MatchManager.Instance.KillFeed -= OnKill;
        subscribed = false;
        StopDeathCam();
    }

    private void Update()
    {
        // MatchManager can spawn after this player does, so subscribe as soon as it exists
        if (!subscribed && MatchManager.Instance != null)
        {
            MatchManager.Instance.KillFeed += OnKill;
            subscribed = true;
        }
    }

    private void OnKill(ulong killerClientId, ulong victim)
    {
        if (victim != self.OwnerClientId) return;

        var t = cam.transform;
        savedLocalPosition = t.localPosition;
        savedLocalRotation = t.localRotation;

        killer = FindPlayer(killerClientId);
        frozenPosition = t.position;
        currentRotation = t.rotation;
        active = true;
    }

    // Every client knows about every spawned object, so we search those instead
    private static Transform FindPlayer(ulong clientId)
    {
        if (clientId == ulong.MaxValue) return null;   // no killer (suicide or the world)

        foreach (var obj in NetworkManager.Singleton.SpawnManager.SpawnedObjectsList)
            if (obj.IsPlayerObject && obj.OwnerClientId == clientId)
                return obj.transform;

        return null;
    }

    private void OnHealthChanged(int previous, int current)
    {
        if (current > 0) StopDeathCam();   // respawned
    }

    private void StopDeathCam()
    {
        if (!active) return;
        active = false;
        killer = null;

        var t = cam.transform;
        t.localPosition = savedLocalPosition;
        t.localRotation = savedLocalRotation;
    }

    private void LateUpdate()
    {
        if (!active) return;

        var t = cam.transform;
        t.position = frozenPosition;

        if (killer != null)   // also false if the killer disconnected and was destroyed
        {
            Vector3 target = killer.position + Vector3.up * targetHeight;
            Vector3 toKiller = target - frozenPosition;
            if (toKiller.sqrMagnitude > 0.001f)
            {
                var wanted = Quaternion.LookRotation(toKiller);
                currentRotation = Quaternion.Slerp(currentRotation, wanted, 1f - Mathf.Exp(-turnSpeed * Time.deltaTime));
            }
        }

        t.rotation = currentRotation;
    }
}