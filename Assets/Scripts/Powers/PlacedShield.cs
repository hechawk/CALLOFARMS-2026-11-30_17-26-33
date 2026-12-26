using Unity.Netcode;
using UnityEngine;

// A planted Combat Shield. Damage and size rays go to the shield of the player who planted it.
public class PlacedShield : NetworkBehaviour, IDamageable, ISizeChangeable, ICopyable
{
    private readonly NetworkVariable<float> size = new(1f);

    private SmoothSize shown;

    public PlayerShield Owner { get; private set; }   // server only

    public void ServerSetUp(PlayerShield owner) => Owner = owner;

    private const float CopyHealth = 150f;
    private float copyHealth;                         // server only. 0 = it isn't a copy, so the player who planted it keeps its health.

    public string CopyName => "shield";

    public CopyRecipe ServerCopy()
    {
        NetworkObject prefab = Copies.PrefabOf(NetworkObject);
        float was = size.Value;
        return (by, ground, facing) => Copies.Spawn(prefab, by, ground, facing, o =>
        {
            var copy = o.GetComponent<PlacedShield>();
            copy.ServerSetUp(by.GetComponent<PlayerShield>());
            copy.size.Value = was;
            copy.copyHealth = CopyHealth;
        });
    }

    public void ServerSetSize(float value) => size.Value = value;

    public bool ServerTakeDamage(in DamageInfo info)
    {
        if (!IsServer || !IsSpawned || Owner == null) return false;
        if (copyHealth <= 0f) return Owner.ServerDamagePlaced(this, info.amount);
        copyHealth -= info.amount / size.Value;
        if (copyHealth <= 0f) NetworkObject.Despawn();
        return true;
    }

    public void ServerChangeScale(in SizeInfo info)
    {
        if (!IsServer || Owner == null) return;
        if (copyHealth > 0f) size.Value = info.Apply(size.Value);
        else Owner.ServerResize(info);
    }

    public override void OnNetworkSpawn()
    {
        shown.Set(size.Value);
        transform.localScale = Vector3.one * size.Value;
    }

    private void Update()
    {
        if (IsSpawned && shown.MoveTowards(size.Value)) transform.localScale = Vector3.one * shown.Shown;
    }
}
