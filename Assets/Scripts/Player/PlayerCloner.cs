using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

// The Cloning Device arm: what has been copied, and the clones that are out. The server decides.
// Does nothing for players without a Cloning Device power.
public class PlayerCloner : NetworkBehaviour
{
    private readonly NetworkVariable<FixedString32Bytes> copied = new(default, NetworkVariableReadPermission.Owner);   // empty = nothing

    private PlayerNetwork net;
    private PlayerBody body;
    private PlayerLoadout loadout;
    private PowerController powers;
    private Movement movement;
    private Health health;
    private bool searched;
    private CloneTargetEffect settings;
    private int slot = -1;

    // Server only
    private CopyRecipe recipe;
    private NetworkObject self;
    private float selfUntil;
    private readonly List<(NetworkObject thing, float until)> placed = new();   // oldest first

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        body = GetComponent<PlayerBody>();
        loadout = GetComponent<PlayerLoadout>();
        powers = GetComponent<PowerController>();
        movement = GetComponent<Movement>();
        health = GetComponent<Health>();
    }

    // ---------------- Server ----------------

    // Beside them if there's room and ground, otherwise right where they are
    public bool ServerCloneSelf(CloneSelfEffect effect)
    {
        float size = transform.lossyScale.y;
        Vector3 spot = transform.position + Vector3.down * (movement.FeetBelow * size);
        foreach (float side in new[] { 1.1f, -1.1f })
        {
            Vector3 way = transform.right * (side * size);
            if (PlaceObjectEffect.TryHit(transform.position, way.normalized, way.magnitude + 0.4f * size, out _) ||
                !PlaceObjectEffect.TryHit(transform.position + way, Vector3.down, size + 0.7f, out RaycastHit ground)) continue;
            spot = ground.point;
            break;
        }

        if (self != null && self.IsSpawned) self.Despawn();
        self = PlayerClone.Recipe(NetworkObject, effect.prefab, effect.health, GetComponent<SizeModifiable>().Current.Value, effect)(net, spot, Facing);
        selfUntil = Time.time + effect.lifetime;
        return true;
    }

    // Copies, or places what was copied. False if there's nothing to copy, or no ground to put it on.
    public bool ServerUse(CloneTargetEffect effect, PowerContext ctx)
    {
        if (recipe == null)
        {
            Component what = Copies.Find(net, effect, ctx.origin, ctx.aim, out string name);
            if (what == null) return false;
            recipe = Copies.RecipeFor(what, net, effect);
            if (recipe == null) return false;
            var text = new FixedString32Bytes();
            text.CopyFromTruncated(name);
            copied.Value = text;
            PuffRpc(what is Collider piece ? piece.bounds.center : what.transform.position, 0.5f);
            powers.ServerStartCooldown(ctx.slot, effect.copyTime);
            return true;
        }

        if (!TryFindGround(ctx, effect, out Vector3 ground)) return false;
        NetworkObject thing = recipe(net, ground, Facing);
        recipe = null;
        copied.Value = default;
        if (thing == null) return false;

        placed.RemoveAll(p => p.thing == null || !p.thing.IsSpawned);
        placed.Add((thing, Time.time + effect.lifetime));
        while (placed.Count > effect.most) Remove(0);
        PuffRpc(ground + Vector3.up * 0.5f, 1f);
        powers.ServerStartCooldown(ctx.slot, effect.placeCooldown);
        return true;
    }

    private Quaternion Facing => Quaternion.Euler(0f, transform.eulerAngles.y, 0f);

    // Where they look, or the ground below that, just in front of anything in the way
    private bool TryFindGround(PowerContext ctx, CloneTargetEffect effect, out Vector3 ground)
    {
        float reach = effect.reach * Mathf.Max(1f, ctx.UserSize);
        bool found = PlaceObjectEffect.TryHit(ctx.origin, ctx.aim, reach, out RaycastHit hit);
        if (!found || hit.normal.y < 0.7f)
        {
            Vector3 from = found ? hit.point + hit.normal * 0.6f : ctx.origin + ctx.aim * reach;
            found = PlaceObjectEffect.TryHit(from, Vector3.down, reach, out hit) && hit.normal.y >= 0.7f;
        }
        ground = hit.point;
        return found;
    }

    private void Remove(int index)
    {
        NetworkObject thing = placed[index].thing;
        placed.RemoveAt(index);
        if (thing == null || !thing.IsSpawned) return;
        PuffRpc(thing.transform.position + Vector3.up * 0.5f, 1f);
        thing.Despawn();
    }

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned) return;
        if (self != null && self.IsSpawned && Time.time >= selfUntil) self.Despawn();
        for (int i = placed.Count - 1; i >= 0; i--)
            if (placed[i].thing == null || !placed[i].thing.IsSpawned || Time.time >= placed[i].until) Remove(i);
    }

    public override void OnNetworkDespawn()
    {
        if (!IsServer || NetworkManager.ShutdownInProgress) return;
        if (self != null && self.IsSpawned) self.Despawn();
        foreach (var (thing, _) in placed)
            if (thing != null && thing.IsSpawned) thing.Despawn();
        placed.Clear();
    }

    // ---------------- Every client ----------------

    [Rpc(SendTo.ClientsAndHost)]
    private void PuffRpc(Vector3 at, float size)
    {
        ParticleSystem look = settings != null ? Instantiate(settings.puff, at, Quaternion.identity) : null;
        if (look != null) look.transform.localScale = Vector3.one * size;
    }

    private void Update()
    {
        if (!IsSpawned || !body.Applied || searched) return;
        searched = true;
        for (int i = 0; i < 4; i++)
        {
            Power power = PowerController.PowerAt(i < 2 ? loadout.leftArm : loadout.rightArm, i % 2);
            if (power == null || power.effects == null) continue;
            foreach (PowerEffect effect in power.effects)
                if (effect is CloneTargetEffect clone) { settings = clone; slot = i; }
        }
    }

    private Component hinted;
    private string hintedName;
    private float nextHint;

    // For the HUD: what a right click would do, or null
    public string Hint()
    {
        if (settings == null || !IsSpawned || slot / 2 != powers.ActiveHand || health.IsDead || !movement.CanAct) return null;
        if (copied.Value.Length > 0) return $"Right click: place the {copied.Value}".Replace("the Player", "Player");
        if (Time.time >= nextHint)
        {
            nextHint = Time.time + 0.1f;
            Vector3 aim = Quaternion.Euler(net.Pitch.Value, transform.eulerAngles.y, 0f) * Vector3.forward;
            hinted = Copies.Find(net, settings, powers.EyePosition, aim, out hintedName);
        }
        return hinted != null ? $"Right click: copy the {hintedName}".Replace("the Player", "Player") : null;
    }
}
