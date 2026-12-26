using System;
using Unity.Netcode;
using UnityEngine;

public enum PlayerAction : byte { Reload }
public enum PlayerEvent : byte { ShotFired, Hit, ReloadStarted, PowerUsed, Damaged, DryFired, ChargeStarted, ChargeCancelled, Blocked, ShieldBroke }

[Flags]
public enum Buttons : byte
{
    None   = 0,
    Jump   = 1 << 0,
    Sprint = 1 << 1,
    LeftClick = 1 << 2,
    RightClick = 1 << 3,
    LeftPower1 = 1 << 4,        // only two-handed arms have separate buttons for these: Q and E
    RightHandActive = 1 << 5,
    Crouch = 1 << 6,
    LeftPower2 = 1 << 7
}

// What other clients need to know to animate a player
[Flags]
public enum PoseFlags : byte { None = 0, Airborne = 1, Crouched = 2, AimLeft = 4, AimRight = 8, Burrowed = 16, MissileUp = 32, MissileDown = 64 }

// Turned into a missile, see PlayerMissile
public enum MissilePhase : byte { None, Rising, Falling }

public static class ButtonsExt
{
    public static bool Has(this Buttons b, Buttons flag) => (b & flag) != 0;
    public static Buttons Set(this Buttons b, Buttons flag, bool on) => on ? (b | flag) : (b & ~flag);
}

public struct InputPayload : INetworkSerializable
{
    public int seq;
    public Vector2 move;
    public float yaw;
    public float pitch;
    public Buttons buttons;
    public bool steering;          // the mouse turns a flying hand instead of the camera
    public Vector2 steer;          // pitch and yaw it has been turned to, only sent while steering

    public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
    {
        s.SerializeValue(ref seq);
        s.SerializeValue(ref move);
        s.SerializeValue(ref yaw);
        s.SerializeValue(ref pitch);

        byte b = (byte)buttons;
        s.SerializeValue(ref b);
        buttons = (Buttons)b;

        s.SerializeValue(ref steering);
        if (steering) s.SerializeValue(ref steer);
    }
}

public struct StatePayload : INetworkSerializable
{
    public int lastProcessedSeq;
    public Vector3 position;
    public float verticalVelocity;
    public Vector3 horizontalVelocity;
    public bool crouched;
    public bool burrowed;
    public float slowed;           // walking speed multiplier, 1 = normal
    public float pace;             // how fast time goes for them, see Tempo
    public MissilePhase missile;
    public float floating;         // how fast a bubble carries them up, 0 = not in one
    public bool waiting;           // for a duel to start
    public bool pulled;            // the rest is only sent while true
    public Vector3 pullPoint;
    public float pullSpeed;

    public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
    {
        s.SerializeValue(ref lastProcessedSeq);
        s.SerializeValue(ref position);
        s.SerializeValue(ref verticalVelocity);
        s.SerializeValue(ref horizontalVelocity);
        s.SerializeValue(ref crouched);
        s.SerializeValue(ref burrowed);
        s.SerializeValue(ref slowed);
        s.SerializeValue(ref pace);
        s.SerializeValue(ref missile);
        s.SerializeValue(ref floating);
        s.SerializeValue(ref waiting);
        s.SerializeValue(ref pulled);
        if (!pulled) return;
        s.SerializeValue(ref pullPoint);
        s.SerializeValue(ref pullSpeed);
    }
}