
using UnityEngine;
using Unity.Netcode;
using System;

public class SizeModifiable : NetworkBehaviour, ISizeChangeable {

    public Transform scalePoint;

    public NetworkVariable<float> Current = new();   // the size they're heading for

    SmoothSize smooth;
    CharacterController controller;   // optional
    float stepOffset;                 // at normal size
    Health health;                    // optional

    void Awake() {
        controller = GetComponent<CharacterController>();
        if (controller != null) stepOffset = controller.stepOffset;
        health = GetComponent<Health>();
    }

    void Show(float size) {
        // Unity won't switch on a controller whose steps are too high for its size
        if (controller != null) controller.stepOffset = stepOffset * Mathf.Min(1f, size);
        scalePoint.localScale = Vector3.one * size;
    }

    void Snap(float size) {
        smooth.Set(size);
        Show(size);
    }

    public event Action<float, float> Changed;

    public override void OnNetworkSpawn() {
        if (IsServer) Current.Value = 1f;

        Current.OnValueChanged += OnCurrentChanged;

        // Apply the initial scale
        Snap(Current.Value);

        // Notify subscribers of the initial value
        Changed?.Invoke(Current.Value, Current.Value);
    }

    public override void OnNetworkDespawn() {
        Current.OnValueChanged -= OnCurrentChanged;
    }

    // Every client and the server ease towards the size by themselves
    void Update() {
        if (IsSpawned && smooth.MoveTowards(Current.Value)) Show(smooth.Shown);
    }

    public void ServerChangeScale(in SizeInfo info) {
        if (!IsServer) return;

        float newSize = Current.Value + info.sizeStep;

        // Go all the way to the limit, but never pull back someone who is already past it
        if (info.sizeStep > 0f) newSize = Mathf.Max(Current.Value, Mathf.Min(newSize, info.maxSize));
        else newSize = Mathf.Min(Current.Value, Mathf.Max(newSize, info.minSize));
        Current.Value = newSize;
    }

    public void OnCurrentChanged(float previous, float current) {
        if (health != null && health.IsDead) Snap(current);   // back to normal for the respawn, with nobody watching

        Changed?.Invoke(previous, current);
    }

    public void ServerResetScale() {
        if (!IsServer) return;

        Current.Value = 1f;
    }
}
