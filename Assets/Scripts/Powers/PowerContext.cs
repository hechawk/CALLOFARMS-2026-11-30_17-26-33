using System.Collections.Generic;
using UnityEngine;

public class PowerContext
{
    public PlayerNetwork net;
    public ulong ownerClientId;
    public Vector3 origin;           // the server's own eye position
    public Vector3 from;             // where the attack comes from, for shields
    public Vector3 aim;              // built on the server from yaw and pitch
    public Vector3 point;            // where effects are centred; starts at origin
    public Vector3 normal;           // which way the surface at point faces; zero if point isn't on a surface
    public float charge = 1f;        // 0 = barely charged, 1 = full; always 1 for powers that don't charge
    public bool cancelled;           // an effect sets this to stop the rest; the use then costs no ammo or cooldown
    public readonly List<GameObject> targets = new();
    public int hand;
    public int slot;                 // 0-1 = left hand, 2-3 = right
    public int animateSlot;          // whose arm animation to play; an effect can pick the hand's other power, or -1 for none
    public bool cooldownLater;       // for powers that go on for a while: the effect starts the cooldown itself with ServerStartCooldown
}