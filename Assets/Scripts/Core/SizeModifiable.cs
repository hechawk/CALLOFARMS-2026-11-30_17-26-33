
using UnityEngine;
using Unity.Netcode;
using System;

public class SizeModifiable : NetworkBehaviour, ISizeChangeable {

    public Transform scalePoint;

    public NetworkVariable<float> Current = new();   // the size they're heading for

    SmoothSize smooth;

    public event Action<float, float> Changed;

    public override void OnNetworkSpawn() {
        if (IsServer) Current.Value = 1f;

        Current.OnValueChanged += OnCurrentChanged;

        // Apply the initial scale
        smooth.Set(Current.Value);
        scalePoint.localScale = Vector3.one * Current.Value;

        // Notify subscribers of the initial value
        Changed?.Invoke(Current.Value, Current.Value);
    }

    public override void OnNetworkDespawn() {
        Current.OnValueChanged -= OnCurrentChanged;
    }

    // Every client and the server ease towards the size by themselves
    void Update() {
        if (IsSpawned && smooth.MoveTowards(Current.Value)) scalePoint.localScale = Vector3.one * smooth.Shown;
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
        Changed?.Invoke(previous, current);
    }

    public void ServerResetScale() {
        if (!IsServer) return;

        Current.Value = 1f;
    }
}
