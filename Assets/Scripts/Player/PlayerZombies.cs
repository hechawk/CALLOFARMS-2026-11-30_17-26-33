using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// The Zombie arm: raising bodies, draining the zombies, and coming back as one after the first death. The server decides.
// Every player has it, because everyone leaves a body when somebody in the match has a Zombie power.
public class PlayerZombies : NetworkBehaviour
{
    private readonly NetworkVariable<bool> rising = new();      // dead, but about to get up again
    private readonly NetworkVariable<bool> undead = new();

    private PlayerNetwork net;
    private PlayerBody body;
    private PlayerLoadout loadout;
    private Movement movement;
    private Health health;
    private bool searched;

    // Server only
    private bool roseBefore;

    private const float BodyDelay = 1.5f;       // the fall is over, and the player's own body disappears just after this
    private const float NearAim = 25f;          // degrees

    public ZombieRaiseEffect Settings { get; private set; }
    public int Slot { get; private set; } = -1;   // the power slot raising is on, or -1
    public bool IsRising => rising.Value;
    public bool IsUndead => undead.Value;

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        body = GetComponent<PlayerBody>();
        loadout = GetComponent<PlayerLoadout>();
        movement = GetComponent<Movement>();
        health = GetComponent<Health>();
        health.ServerDamaged += OnServerDamaged;
    }

    public override void OnDestroy()
    {
        health.ServerDamaged -= OnServerDamaged;
        base.OnDestroy();
    }

    private void FindPower()
    {
        searched = true;
        for (int slot = 0; slot < 4; slot++)
        {
            Power power = PowerController.PowerAt(slot < 2 ? loadout.leftArm : loadout.rightArm, slot % 2);
            if (power == null || power.effects == null) continue;
            foreach (PowerEffect effect in power.effects)
                if (effect is ZombieRaiseEffect raise) { Settings = raise; Slot = slot; return; }
        }
    }

    // ---------------- Server ----------------

    private void OnServerDamaged(DamageInfo info, bool lethal)
    {
        if (!lethal) return;
        undead.Value = false;

        bool ground = PlaceObjectEffect.TryHit(transform.position, Vector3.down, 100f, out _);   // not if they fell off the map
        bool away = DuelArena.Instance != null && DuelArena.Instance.Contains(transform.position);
        if (Settings != null && !roseBefore && ground && !away)
        {
            roseBefore = rising.Value = true;
            return;
        }

        Vector3 from = Quaternion.Inverse(transform.rotation) * (info.hitPoint - transform.position);
        StartCoroutine(LeaveBody(from.x * from.x + from.z * from.z < 0.0001f || from.z > 0f));   // the same way as PlayerAnimator
    }

    private IEnumerator LeaveBody(bool onBack)
    {
        yield return new WaitForSeconds(BodyDelay);
        ZombieRaiseEffect effect = Settings;
        foreach (PlayerZombies other in FindObjectsByType<PlayerZombies>())
            if (effect == null) effect = other.Settings;

        float size = transform.lossyScale.y;
        Vector3 feet = transform.position + Vector3.down * (movement.FeetBelow * size);
        if (effect == null || !IsSpawned || !health.IsDead || !PlaceObjectEffect.TryHit(transform.position, Vector3.down, 100f, out _)) yield break;

        Zombie left = Instantiate(effect.prefab, feet, Quaternion.Euler(0f, transform.eulerAngles.y, 0f));
        left.ServerSetUp(effect, body.loadout.Value, OwnerClientId, size, onBack);
        left.NetworkObject.Spawn(true);
    }

    // Called when it's time to respawn. True if they get up where they fell instead of at a spawn point.
    public bool ServerRise()
    {
        if (!IsServer || !rising.Value) return false;
        rising.Value = false;
        undead.Value = true;
        return true;
    }

    public int ServerCount()
    {
        int count = 0;
        foreach (Zombie zombie in Zombie.All)
            if (zombie.ServerOwner == net) count++;
        return count;
    }

    // False if there's no body to raise, or they have enough zombies
    public bool ServerRaise(ZombieRaiseEffect effect, Vector3 eye, Vector3 aim)
    {
        if (ServerCount() >= effect.most) return false;
        Zombie found = FindBody(effect, eye, aim);
        if (found == null) return false;
        found.ServerRaise(net, effect);
        return true;
    }

    // Takes only what they need, the same from each. False if they aren't hurt or there's no zombie near.
    public bool ServerDrain(float amount, float range)
    {
        if (!health.ServerIsHurt) return false;
        float size = transform.lossyScale.y;
        var near = new List<Zombie>();
        foreach (Zombie zombie in Zombie.All)
            if (zombie.ServerOwner == net && Vector3.Distance(zombie.transform.position, transform.position) <= range * size && !DuelArena.Separates(zombie.transform.position, transform.position)) near.Add(zombie);
        if (near.Count == 0) return false;

        near.Sort((a, b) => a.ServerHealthLeft.CompareTo(b.ServerHealthLeft));   // so the strong ones make up for the weak ones
        float left = Mathf.Min(amount * size, health.Max - health.Current.Value + 0.5f), got = 0f;
        for (int i = 0; i < near.Count; i++)
        {
            float gave = near[i].ServerDrain(left / (near.Count - i));
            left -= gave;
            got += gave;
        }
        GetComponent<PlayerHealer>().ServerHealed(got);
        return true;
    }

    public override void OnNetworkDespawn()
    {
        if (!IsServer || NetworkManager.ShutdownInProgress) return;
        foreach (Zombie zombie in Zombie.All.ToArray())
            if (zombie.IsSpawned && zombie.ServerOwner == net) zombie.NetworkObject.Despawn();
    }

    // ---------------- Every client ----------------

    // The body they look at, or null
    public Zombie FindBody(ZombieRaiseEffect effect, Vector3 eye, Vector3 aim)
    {
        Zombie best = null;
        float smallest = NearAim, range = effect.range * Mathf.Max(1f, transform.lossyScale.y);
        foreach (Zombie zombie in Zombie.All)
        {
            if (!zombie.IsBody) continue;
            Vector3 way = zombie.Middle - eye;
            float angle = Vector3.Angle(aim, way);
            if (way.magnitude > range || angle >= smallest || PlaceObjectEffect.TryHit(eye, way.normalized, way.magnitude, out _)) continue;
            smallest = angle;
            best = zombie;
        }
        return best;
    }

    private bool shownUndead;

    private void Update()
    {
        if (!IsSpawned || !body.Applied) return;
        if (!searched) FindPower();
        if (undead.Value == shownUndead) return;
        shownUndead = undead.Value;
        foreach (ModularCharacter character in GetComponentsInChildren<ModularCharacter>(true)) ZombieLook.Tint(character.Parts, shownUndead);   // their own arms too
    }
}
