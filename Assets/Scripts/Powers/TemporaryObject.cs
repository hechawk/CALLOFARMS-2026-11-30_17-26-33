using Unity.Netcode;
using UnityEngine;

// Something spawned over the network that goes away by itself, like an explosion or a smoke cloud.
public class TemporaryObject : NetworkBehaviour
{
    [SerializeField] private float lifetime = 2f;

    private float age;

    private void Update()
    {
        if (!IsServer || !IsSpawned) return;
        age += Time.deltaTime;
        if (age >= lifetime) NetworkObject.Despawn();
    }
}
