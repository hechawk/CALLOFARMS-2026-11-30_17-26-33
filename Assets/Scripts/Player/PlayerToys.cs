using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// The Toygun arm: how many soldiers are in the gun, and which ones are out. Broken ones are slowly replaced.
// The server decides. Does nothing for players without a Toy Shoot power.
public class PlayerToys : NetworkBehaviour
{
    private readonly NetworkVariable<byte> loaded = new();

    private PlayerBody body;
    private PlayerLoadout loadout;
    private PowerBeams beams;
    private bool searched;

    // Server only
    private readonly List<ToySoldier> soldiers = new();
    private float refillAt;      // 0 = nothing to refill

    public ToyShootEffect Settings { get; private set; }
    public int Slot { get; private set; } = -1;   // the power slot shooting them is on, or -1
    public int Loaded => loaded.Value;
    public Vector3 HandPosition => beams.HandPosition(Slot / 2);

    private void Awake()
    {
        body = GetComponent<PlayerBody>();
        loadout = GetComponent<PlayerLoadout>();
        beams = GetComponent<PowerBeams>();
    }

    private void Update()
    {
        if (IsSpawned && body.Applied && !searched) FindGun();
    }

    private void FindGun()
    {
        searched = true;
        for (int slot = 0; slot < 4 && Settings == null; slot++)
        {
            Power power = PowerController.PowerAt(slot < 2 ? loadout.leftArm : loadout.rightArm, slot % 2);
            if (power == null || power.effects == null) continue;
            foreach (PowerEffect effect in power.effects)
                if (effect is ToyShootEffect toys) { Settings = toys; Slot = slot; }
        }
        if (IsServer && Settings != null) loaded.Value = (byte)Settings.count;
    }

    // ---------------- Server ----------------

    // False if the gun is empty
    public bool ServerShoot(PowerContext ctx)
    {
        if (Settings == null || loaded.Value == 0) return false;
        loaded.Value--;

        // From beside the head, unless there's a wall
        float size = ctx.UserSize;
        Vector3 from = ctx.origin, side = Vector3.Cross(Vector3.up, ctx.aim).normalized * (Slot < 2 ? -0.25f : 0.25f);
        Vector3 to = (side + Vector3.down * 0.2f + ctx.aim * 0.6f) * size;
        if (!PlaceObjectEffect.TryHit(from, to.normalized, to.magnitude + 0.15f * size, out _)) from += to;

        Vector3 forward = Vector3.ProjectOnPlane(ctx.aim, Vector3.up);
        ToySoldier soldier = Instantiate(Settings.prefab, from, Quaternion.LookRotation(forward.sqrMagnitude > 0.001f ? forward : transform.forward));
        soldier.ServerSetUp(this, Settings, size, ctx.aim * Settings.shootSpeed);
        soldier.NetworkObject.SpawnWithOwnership(OwnerClientId);   // so it goes away if the player leaves
        soldiers.Add(soldier);
        return true;
    }

    // False if none were out
    public bool ServerCallBack()
    {
        bool any = false;
        foreach (ToySoldier soldier in soldiers)
            if (soldier != null && soldier.ServerReturn()) any = true;
        return any;
    }

    public void ServerCameHome(ToySoldier soldier)
    {
        if (soldiers.Remove(soldier)) loaded.Value++;
    }

    private void FixedUpdate()
    {
        if (!IsSpawned || !IsServer || Settings == null) return;

        soldiers.RemoveAll(s => s == null || !s.IsSpawned);
        if (loaded.Value + soldiers.Count >= Settings.count) { refillAt = 0f; return; }
        if (refillAt == 0f) refillAt = Time.time + GetComponent<PowerController>().CooldownFor(Settings.refillTime);
        else if (Time.time >= refillAt)
        {
            loaded.Value++;
            refillAt = 0f;
        }
    }
}
