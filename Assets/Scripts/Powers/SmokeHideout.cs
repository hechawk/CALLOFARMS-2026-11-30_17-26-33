using Unity.Netcode;
using UnityEngine;

// The Cigarette's smoke. Whoever blew it can't be seen while they're in it, see PlayerSmoke. Its pivot is in the middle.
public class SmokeHideout : NetworkBehaviour
{
    [Tooltip("Metres from the middle to the edge, at normal size")]
    [SerializeField] private float radius = 2f;
    [Tooltip("Seconds until it's gone")]
    [SerializeField] private float lifetime = 6f;
    [Tooltip("Has to stop making new smoke a bit before the lifetime is over")]
    [SerializeField] private ParticleSystem smoke;
    [Tooltip("How much of it is left on the screen of whoever blew it, so they can still see")]
    [SerializeField, Range(0f, 1f)] private float ownAlpha = 0.25f;

    private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

    private SizeModifiable size;
    private Material thin;   // the owner's own copy
    private float age;

    private void Awake() => size = GetComponent<SizeModifiable>();

    public bool Contains(Vector3 point) => IsSpawned && Vector3.Distance(point, transform.position) <= radius * size.Shown;

    public override void OnNetworkSpawn()
    {
        if (!IsOwner) return;
        thin = smoke.GetComponent<ParticleSystemRenderer>().material;
        Color color = thin.GetColor(BaseColor);
        color.a *= ownAlpha;
        thin.SetColor(BaseColor, color);
    }

    public override void OnDestroy()
    {
        if (thin != null) Destroy(thin);
        base.OnDestroy();
    }

    private void Update()
    {
        if (!IsServer || !IsSpawned) return;
        age += Time.deltaTime;
        if (age >= lifetime) NetworkObject.Despawn();
    }
}
