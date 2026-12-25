using Unity.Netcode;
using UnityEngine;

// The Bubble Gun's shield: stops attacks from outside, while everything inside can shoot out. Players walk through it.
// Its collider is on the Ignore Raycast layer, like the one on Bubble.
public class BubbleDome : NetworkBehaviour, IDamageable, ISizeChangeable
{
    [SerializeField] private Renderer look;
    [SerializeField] private SphereCollider shell;
    [SerializeField] private ParticleSystem popLook;
    [Tooltip("Its colour when it's nearly broken")]
    [SerializeField, ColorUsage(true, true)] private Color worn = Color.red;

    private readonly NetworkVariable<float> strength = new(1f);   // 1 = new, 0 = broken

    private readonly NetworkVariable<float> size = new(1f);

    // Server only
    private float health, maxHealth, timeLeft;   // health at normal size

    private SmoothSize shown;
    private float normalRadius;

    private void Awake() => normalRadius = shell.radius;

    private static readonly int Tint = Shader.PropertyToID("_Tint");
    private MaterialPropertyBlock block;
    private Color normal;
    private float grown;

    // For sweeps, which also find what they start in: only something coming in from outside is stopped.
    // Thin rays don't need this, they never hit a sphere from the inside.
    public bool Blocks(Vector3 from, Vector3 direction)
    {
        Vector3 toMiddle = transform.position - from;
        return toMiddle.magnitude > shell.radius && Vector3.Dot(toMiddle, direction) > 0f;
    }

    public void ServerStart(float time, float damage, float startSize)
    {
        size.Value = startSize;
        timeLeft = time;
        health = maxHealth = damage;
    }

    public bool ServerTakeDamage(in DamageInfo info)
    {
        if (!IsServer || !IsSpawned || health <= 0f) return false;
        health -= info.amount / size.Value;   // a bigger one takes more
        strength.Value = Mathf.Clamp01(health / maxHealth);
        if (health <= 0f) NetworkObject.Despawn();
        return true;
    }

    public void ServerChangeScale(in SizeInfo info)
    {
        if (IsServer && IsSpawned) size.Value = info.Apply(size.Value);
    }

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned || health <= 0f) return;
        timeLeft -= Time.fixedDeltaTime;
        if (timeLeft > 0f) return;
        health = 0f;
        NetworkObject.Despawn();
    }

    // ---------------- Every client ----------------

    public override void OnNetworkSpawn()
    {
        block = new MaterialPropertyBlock();
        normal = look.sharedMaterial.GetColor(Tint);
        look.transform.localScale = Vector3.zero;
        shown.Set(size.Value);
        shell.radius = normalRadius * size.Value;
    }

    private void Update()
    {
        if (!IsSpawned) return;
        if (shown.MoveTowards(size.Value)) shell.radius = normalRadius * shown.Shown;
        grown = Mathf.Lerp(grown, 1f, 1f - Mathf.Exp(-14f * Time.deltaTime));
        look.transform.localScale = Vector3.one * (shell.radius * 2f * grown);
        block.SetColor(Tint, Color.Lerp(worn, normal, strength.Value));
        look.SetPropertyBlock(block);
    }

    public override void OnNetworkDespawn() => Bubble.Pop(popLook, transform.position, shell.radius);
}
