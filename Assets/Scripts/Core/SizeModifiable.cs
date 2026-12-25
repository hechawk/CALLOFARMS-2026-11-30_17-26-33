
using UnityEngine;
using Unity.Netcode;
using System;
using System.Collections.Generic;

// Lets grow and shrink rays change something's size. Everything on it, colliders included, scales along.

public class SizeModifiable : NetworkBehaviour, ISizeChangeable {

    public Transform scalePoint;

    [Tooltip("For things without a collider, like projectiles: rays find it when they pass close by")]
    [SerializeField] bool loose;

    public NetworkVariable<float> Current = new(1f);   // the size they're heading for

    public static readonly List<SizeModifiable> Loose = new();

    SmoothSize smooth;
    Vector3 normalScale;
    CharacterController controller;   // optional
    float stepOffset;                 // at normal size
    Health health;                    // optional

    // The size it has right now, on its way to Current
    public float Shown => smooth.Shown;

    void Awake() {
        normalScale = scalePoint.localScale;
        smooth.Set(1f);
        controller = GetComponent<CharacterController>();
        if (controller != null) stepOffset = controller.stepOffset;
        health = GetComponent<Health>();
    }

    void Show(float size) {
        // Unity won't switch on a controller whose steps are too high for its size
        if (controller != null) controller.stepOffset = stepOffset * Mathf.Min(1f, size);
        scalePoint.localScale = normalScale * size;
    }

    void Snap(float size) {
        smooth.Set(size);
        Show(size);
    }

    public event Action<float, float> Changed;

    public override void OnNetworkSpawn() {
        if (loose) Loose.Add(this);
        Current.OnValueChanged += OnCurrentChanged;

        // Apply the initial scale
        Snap(Current.Value);

        // Notify subscribers of the initial value
        Changed?.Invoke(Current.Value, Current.Value);
    }

    public override void OnNetworkDespawn() {
        Current.OnValueChanged -= OnCurrentChanged;
        Loose.Remove(this);
    }

    // Server only. Before spawning it: the size it starts with.
    public void ServerStartAt(float size) => Current.Value = size;

    // Every client and the server ease towards the size by themselves
    void Update() {
        if (IsSpawned && smooth.MoveTowards(Current.Value)) Show(smooth.Shown);
    }

    public void ServerChangeScale(in SizeInfo info) {
        if (IsServer && IsSpawned) Current.Value = info.Apply(Current.Value);
    }

    public void OnCurrentChanged(float previous, float current) {
        if (health != null && health.IsDead) Snap(current);   // back to normal for the respawn, with nobody watching

        Changed?.Invoke(previous, current);
    }

    // The nearest loose thing a ray passes, or null. It's easier to hit further away, because they're small and fast.
    public static SizeModifiable FindLoose(Vector3 from, Vector3 direction, float distance) {
        SizeModifiable nearest = null;
        foreach (SizeModifiable thing in Loose) {
            Vector3 to = thing.transform.position - from;
            float along = Vector3.Dot(to, direction);
            if (along < 0f || along > distance) continue;
            if ((to - direction * along).magnitude > 0.35f * Mathf.Max(1f, thing.Shown) + 0.025f * along) continue;
            nearest = thing;
            distance = along;
        }
        return nearest;
    }

    // For rays: something thrown that's in front of what it hit, or stuck in it, becomes the target instead.
    // Someone with a hook in them is still hit themselves.
    public static void AimAtLoose(PowerContext ctx) {
        bool hitPlayer = ctx.targets.Exists(t => t.GetComponentInParent<Movement>() != null);
        SizeModifiable loose = FindLoose(ctx.origin, ctx.aim, Vector3.Distance(ctx.origin, ctx.point) + (hitPlayer ? 0f : 0.3f));
        if (loose == null) return;
        ctx.point = loose.transform.position;
        ctx.targets.Clear();
        ctx.targets.Add(loose.gameObject);
    }

    public void ServerResetScale() {
        if (!IsServer) return;

        Current.Value = 1f;
    }
}
