
using UnityEngine;
using Unity.Netcode;
using System;

public class SizeModifiable : NetworkBehaviour, ISizeChangeable {

    public Transform scalePoint;

    public NetworkVariable<float> Current = new();

    public event Action<float, float> Changed;

    public override void OnNetworkSpawn() {
        if (IsServer) Current.Value = 1f;

        Current.OnValueChanged += OnCurrentChanged;

        // Apply the initial scale
        scalePoint.localScale = Vector3.one * Current.Value;

        // Notify subscribers of the initial value
        Changed?.Invoke(Current.Value, Current.Value);
    }

    public override void OnNetworkDespawn() {
        Current.OnValueChanged -= OnCurrentChanged;
    }

    public void ServerChangeScale(in SizeInfo info) {
        if (!IsServer) return;

        float newSize = Current.Value + info.sizeStep;

        if (newSize >= info.minSize && newSize <= info.maxSize) {
            Current.Value = newSize;
        }
    }

    public void OnCurrentChanged(float previous, float current) {
        scalePoint.localScale = Vector3.one * current;

        Changed?.Invoke(previous, current);
    }

    public void ServerResetScale() {
        if (!IsServer) return;

        Current.Value = 1f;
    }
}
