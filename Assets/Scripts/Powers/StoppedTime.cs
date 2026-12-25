using Unity.Netcode;
using UnityEngine;

// The look of stopped time: a sphere that shoots out, stays while it lasts and falls back in. StopTimeEffect does the stopping.
public class StoppedTime : NetworkBehaviour
{
    [Tooltip("1 metre across")]
    [SerializeField] private Renderer sphere;
    [SerializeField] private float openTime = 0.18f;
    [SerializeField] private float closeTime = 0.25f;

    private readonly NetworkVariable<float> radius = new();
    private readonly NetworkVariable<float> seconds = new();
    private float age;

    // Server only
    public void ServerShow(float reach, float time)
    {
        radius.Value = reach;
        seconds.Value = time;
        NetworkObject.Spawn();
    }

    public override void OnNetworkSpawn() => sphere.transform.localScale = Vector3.zero;

    private void Update()
    {
        if (!IsSpawned) return;
        age += Time.deltaTime;
        float open = Mathf.SmoothStep(0f, 1f, age / openTime) * Mathf.SmoothStep(1f, 0f, (age - seconds.Value) / closeTime);
        sphere.transform.localScale = Vector3.one * (radius.Value * 2f * open);
        if (IsServer && age >= seconds.Value + closeTime) NetworkObject.Despawn();
    }
}
