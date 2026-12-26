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
    public float size = 1f;          // of the thing doing it, e.g. a grown grenade: scales damage or blast radius
    public float damage = 1f;        // multiplies the damage, e.g. less for an arrow that was barely drawn
    public float spread = 1f;        // of a gun that's aimed; less = more accurate
    public float farDamage = 1f;     // multiplies the damage of hits further away than farFrom, for a gun with a Scope on it
    public float farFrom;
    public float FarBonus(Vector3 hit) => Vector3.Distance(origin, hit) > farFrom ? farDamage : 1f;
    public bool shot;                // a bullet, laser or projectile, which a lightsaber can stop
    public float charge = 1f;        // 0 = barely charged, 1 = full; always 1 for powers that don't charge
    public bool friendlyBeam;        // the ray helps who it hits, so it's shown as the power's friendlyBeamPrefab
    public bool cancelled;           // an effect sets this to stop the rest; the use then costs no ammo or cooldown
    public readonly List<GameObject> targets = new();
    public readonly List<Vector3> bulletEnds = new();   // where each bullet of a gun ended up, for the tracers
    public int hand;
    public int slot;                 // 0-1 = left hand, 2-3 = right
    public int animateSlot;          // whose arm animation to play; an effect can pick the hand's other power, or -1 for none
    // How big the player is, for what they make or throw
    public float UserSize => net != null && net.TryGetComponent(out SizeModifiable user) ? user.Current.Value : 1f;

    public bool cooldownLater;       // for powers that go on for a while: the effect starts the cooldown itself with ServerStartCooldown
}