using UnityEngine;
using Unity.Netcode.Components;

public class PlayerLook : MonoBehaviour
{
    [SerializeField] Transform pitchPivot;
    [SerializeField] Camera cam;
    [SerializeField] AudioListener listener;
    [SerializeField] float sensitivity = 0.1f;
    [SerializeField] float minPitch = -85f, maxPitch = 85f;

    PlayerNetwork net;
    NetworkTransform netTransform;

    public float Yaw { get; private set; }     // owner: accumulated look
    public float Pitch { get; private set; }
    public Camera Camera => cam;

    InputSystem_Actions controls;

    void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        net.Spawned += OnSpawned;
        net.Despawned += OnDespawned;
        net.CollectInput += OnCollectInput;
        net.ServerInputProcessed += OnServerInput;
        netTransform = GetComponent<NetworkTransform>();
        controls = new InputSystem_Actions();
    }

    void OnSpawned()
    {
        if (net.IsOwner)
        {
            controls.Player.Enable();
            cam.enabled = true;
            listener.enabled = true;
            Yaw = transform.eulerAngles.y;
            Cursor.lockState = CursorLockMode.Locked;
        }
        if (net.IsOwner && !net.IsServer)
        {
            netTransform.enabled = false;
        }
    }

    void OnDespawned()
    {
        controls.Player.Disable();

        if (net.IsOwner)
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }

    void OnDestroy()
    {
        net.Spawned -= OnSpawned;
        net.Despawned -= OnDespawned;
        net.CollectInput -= OnCollectInput;
        net.ServerInputProcessed -= OnServerInput;

        controls.Player.Disable();
        controls.Dispose();
    }

    void OnCollectInput(ref InputPayload input)
    {
        input.yaw = Yaw;
        input.pitch = Pitch;
    }

    // Server writes the pitch to the hub; everyone else reads it from there to tilt the head.
    void OnServerInput(InputPayload input)
        => net.Pitch.Value = Mathf.Clamp(input.pitch, minPitch, maxPitch);

    void Update()
    {
        if (net.IsOwner)
        {
            // Mouse delta is already per frame, so don't multiply by deltaTime.
            Vector2 look = PauseMenu.IsOpen ? Vector2.zero : controls.Player.Look.ReadValue<Vector2>() * sensitivity;
            Yaw += look.x;
            Pitch = Mathf.Clamp(Pitch - look.y, minPitch, maxPitch);

            transform.rotation = Quaternion.Euler(0f, Yaw, 0f);
            pitchPivot.localRotation = Quaternion.Euler(Pitch, 0f, 0f);
        }
        else
        {
            pitchPivot.localRotation = Quaternion.Euler(net.Pitch.Value, 0f, 0f);
        }
    }
}