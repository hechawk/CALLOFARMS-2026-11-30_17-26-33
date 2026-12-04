using UnityEngine;
using Unity.Netcode;
using Unity.Netcode.Components;
using System.Collections.Generic;

public class PlayerLook : MonoBehaviour
{
    [SerializeField] Transform pitchPivot;     // child of the player, holds the camera / head
    [SerializeField] Camera cam;               // disabled on the prefab
    [SerializeField] AudioListener listener;   // disabled on the prefab
    [SerializeField] float sensitivity = 0.1f;
    [SerializeField] float minPitch = -85f, maxPitch = 85f;
    [SerializeField] AnimationCurve headBob;

    PlayerNetwork net;
    NetworkTransform netTransform;

    public float Yaw { get; private set; }     // owner: accumulated look
    public float Pitch { get; private set; }

    // Server writes, everyone reads. Remote players use it to tilt the head.
    public NetworkVariable<float> NetPitch = new();

    InputSystem_Actions controls;

    void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        net.Spawned += OnSpawned;
        net.CollectInput += OnCollectInput;
        net.ServerInputProcessed += OnServerInput;
        netTransform = GetComponent<NetworkTransform>();
        controls = new InputSystem_Actions();
    }

    void OnDestroy() {
        net.Spawned -= OnSpawned;
        net.CollectInput -= OnCollectInput;
        net.ServerInputProcessed -= OnServerInput;
    }

    void OnSpawned()
    {
        if (net.IsOwner) {
            controls.Player.Enable();
            cam.enabled = true;
            listener.enabled = true;
            Yaw = transform.eulerAngles.y;
            Cursor.lockState = CursorLockMode.Locked;            
        }
        if (net.IsOwner && !net.IsServer) {
            netTransform.enabled = false;
        }
    }


    void OnCollectInput(ref InputPayload input) 
    {
        input.yaw = Yaw;
        input.pitch = Pitch;
    }

    void OnServerInput(InputPayload input)
        => net.Pitch.Value = Mathf.Clamp(input.pitch, minPitch, maxPitch);

    // Remote players' head tilt in Update: pitchPivot.localRotation = Quaternion.Euler(net.Pitch.Value, 0f, 0f);

    void Update() {
        if (net.IsOwner)
        {
            // Mouse delta is already per frame, so don't multiply by deltaTime.
            Vector2 look = controls.Player.Look.ReadValue<Vector2>() * sensitivity;
            Yaw += look.x;
            Pitch = Mathf.Clamp(Pitch - look.y, minPitch, maxPitch);

            transform.rotation = Quaternion.Euler(0f, Yaw, 0f);
            pitchPivot.localRotation = Quaternion.Euler(Pitch, 0f, 0f);
        }
        else
        {
            pitchPivot.localRotation = Quaternion.Euler(NetPitch.Value, 0f, 0f);
        }
    }

}