using Unity.Netcode;
using UnityEngine;

// A planted Combat Shield. Damage and size rays go to the shield of the player who planted it.
public class PlacedShield : NetworkBehaviour, IDamageable, ISizeChangeable
{
    private readonly NetworkVariable<float> size = new(1f);

    private SmoothSize shown;

    public PlayerShield Owner { get; private set; }   // server only

    public void ServerSetUp(PlayerShield owner) => Owner = owner;

    public void ServerSetSize(float value) => size.Value = value;

    public bool ServerTakeDamage(in DamageInfo info) => IsServer && Owner != null && Owner.ServerDamagePlaced(this, info.amount);

    public void ServerChangeScale(in SizeInfo info)
    {
        if (IsServer && Owner != null) Owner.ServerResize(info);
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
