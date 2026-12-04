using System.Collections.Generic;
using UnityEngine;

public class PowerContext
{
    public PlayerNetwork net;
    public ulong ownerClientId;
    public Vector3 origin;           // the server's own eye position
    public Vector3 aim;              // built on the server from yaw and pitch
    public Vector3 point;            // where effects are centred; starts at origin
    public readonly List<GameObject> targets = new();
    public int hand;
}