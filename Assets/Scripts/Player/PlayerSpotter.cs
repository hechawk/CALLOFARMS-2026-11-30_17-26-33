using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;

// The Scope arm: looking through it, marking enemies, and putting it on the gun in the other hand.
// The server decides; every client shows the scope on the gun and its glint. Only the player themselves sees who is marked.
[DefaultExecutionOrder(1000)]   // after the animations have moved the hands
public class PlayerSpotter : NetworkBehaviour
{
    [Tooltip("Goes on top of the gun. The pivot sits on the gun, Z forwards.")]
    [SerializeField] private GameObject mountedPrefab;
    [Tooltip("Drawn over marked enemies, also through walls")]
    [SerializeField] private Material markMaterial;
    [Tooltip("Flash on the lens that others see when it points at them")]
    [SerializeField] private GameObject glintPrefab;
    [SerializeField] private float glintAngle = 25f;

    private readonly NetworkVariable<bool> looking = new();
    private readonly NetworkVariable<bool> mounted = new();
    private readonly NetworkVariable<byte> progress = new(0, NetworkVariableReadPermission.Owner);   // of marking someone, in percent

    private PlayerNetwork net;
    private PlayerBody body;
    private PlayerLoadout loadout;
    private PlayerGuns guns;
    private PlayerHeldItems items;
    private PlayerAnimator playerAnimator;
    private PowerController powers;
    private PlayerDisarm disarm;
    private Movement movement;
    private Health health;
    private PlayerAds ads;

    private ScopeLookEffect look;
    private ScopeMountEffect mount;
    private int lookSlot = -1;
    private bool searched, shownAway;

    // Server only
    private Vector3 aim = Vector3.forward;
    private Movement watched;
    private float watchedFor, markAgainAt;

    // Every client
    private readonly Transform[] shownOn = new Transform[2];   // the gun others see, and the one in first person
    private readonly GameObject[] shownScope = new GameObject[2];
    private GameObject glint;

    // The player themselves
    private class Mark
    {
        public GameObject player;
        public Health health;
        public float until;
        public GameObject root;
        public readonly List<(Transform copy, Transform original)> follow = new();
    }
    private readonly List<Mark> marks = new();

    private int ScopeHand => lookSlot / 2;
    private int GunHand => 1 - ScopeHand;

    public bool IsLooking => looking.Value;
    public float LookFov => look != null ? look.fov : 80f;
    public bool IsMounted => mounted.Value;
    public float MarkProgress => progress.Value / 100f;

    // Whether the scope is on the gun in this hand. -1 = no hand
    public bool IsMountedOn(int hand) => mounted.Value && mount != null && hand == GunHand;
    public float MountFov => mount != null ? mount.fov : 80f;

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        body = GetComponent<PlayerBody>();
        loadout = GetComponent<PlayerLoadout>();
        guns = GetComponent<PlayerGuns>();
        items = GetComponent<PlayerHeldItems>();
        playerAnimator = GetComponent<PlayerAnimator>();
        powers = GetComponent<PowerController>();
        disarm = GetComponent<PlayerDisarm>();
        movement = GetComponent<Movement>();
        health = GetComponent<Health>();
        ads = GetComponent<PlayerAds>();
        net.ServerInputProcessed += OnServerInput;
    }

    public override void OnDestroy()
    {
        net.ServerInputProcessed -= OnServerInput;
        foreach (Mark mark in marks)
            if (mark.root != null) Destroy(mark.root);
        if (glint != null) Destroy(glint);
        base.OnDestroy();
    }

    private BodyPart Arm(int hand) => hand == 0 ? loadout.leftArm : loadout.rightArm;

    private void FindScope()
    {
        searched = true;
        for (int slot = 0; slot < 4; slot++)
        {
            Power power = PowerController.PowerAt(Arm(slot / 2), slot % 2);
            if (power == null || power.effects == null) continue;
            foreach (PowerEffect effect in power.effects)
            {
                if (effect is ScopeLookEffect l) { look = l; lookSlot = slot; }
                if (effect is ScopeMountEffect m) mount = m;
            }
        }
    }

    // The gun in the other hand it could go on, or null. It has to be one that aims, without a scope of its own.
    private Power MountableGun()
    {
        if (look == null || mount == null) return null;
        BodyPart arm = Arm(GunHand);
        Power gun = PowerController.PowerAt(arm, 0);
        return gun != null && gun.gunPrefab != null && !gun.gunPrefab.HasScope && PowerController.PowerAt(arm, 1) == null ? gun : null;
    }

    // The player themselves, for the HUD: what a right click would do, or null
    public string Hint()
    {
        if (look == null || mount == null || powers.ActiveHand != ScopeHand || looking.Value || health.IsDead || !movement.CanAct || disarm.IsTaken(ScopeHand)) return null;
        if (mounted.Value) return "Right click: take the scope off";
        Power gun = MountableGun();
        if (gun == null || disarm.IsTaken(GunHand)) return null;
        return string.IsNullOrEmpty(gun.gunName) ? "Right click: put it on your gun" : $"Right click: put it on your {gun.gunName}";
    }

    // ---------------- Server ----------------

    public bool ServerLook()
    {
        if (!IsServer || look == null || mounted.Value || !movement.CanAct || health.IsDead) return false;
        looking.Value = true;
        movement.ServerSetSlowed(look.walkSpeed);
        return true;
    }

    // False if there's no gun to put it on
    public bool ServerToggleMount()
    {
        if (!IsServer || mount == null || looking.Value) return false;
        if (!mounted.Value && (MountableGun() == null || disarm.IsTaken(GunHand))) return false;
        mounted.Value = !mounted.Value;
        return true;
    }

    // Called for every shot
    public void ServerImprove(PowerContext ctx)
    {
        if (!IsMountedOn(ctx.hand) || powers.AimingHand != ctx.hand) return;
        ctx.spread = mount.spread;
        ctx.farDamage = mount.farDamage;
        ctx.farFrom = mount.farFrom;
    }

    private void OnServerInput(InputPayload input)
    {
        aim = Quaternion.Euler(Mathf.Clamp(input.pitch, -85f, 85f), input.yaw, 0f) * Vector3.forward;
        if (!looking.Value || movement.Stopped) return;

        int hand = input.buttons.Has(Buttons.RightHandActive) ? 1 : 0;
        if (hand != ScopeHand || !input.buttons.Has(lookSlot % 2 == 0 ? Buttons.LeftClick : Buttons.RightClick)) StopLooking();
        else Watch(Time.fixedDeltaTime);
    }

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned || look == null) return;
        if (looking.Value && (health.IsDead || !movement.CanAct || disarm.IsTaken(ScopeHand))) StopLooking();
        if (mounted.Value && MountableGun() == null) mounted.Value = false;   // a found gun that was thrown away
    }

    private void StopLooking()
    {
        looking.Value = false;
        movement.ServerSetSlowed(1f);
        watched = null;
        progress.Value = 0;
    }

    private void Watch(float dt)
    {
        Movement seen = InTheMiddle();
        if (seen != watched) watchedFor = markAgainAt = 0f;
        watched = seen;
        if (seen == null) { progress.Value = 0; return; }

        watchedFor += dt;
        if (watchedFor >= look.markTime && Time.time >= markAgainAt)
        {
            markAgainAt = Time.time + 0.5f;   // keeps the mark going while they stay in view
            MarkRpc(seen.GetComponent<NetworkObject>(), look.markedFor);
        }
        progress.Value = (byte)(5 * Mathf.CeilToInt(Mathf.Clamp01(watchedFor / look.markTime) * 20f));   // in steps, so it isn't sent all the time
    }

    private Movement InTheMiddle()
    {
        var ctx = new PowerContext { net = net, origin = powers.EyePosition, aim = aim };
        Movement best = null;
        float bestAngle = float.MaxValue;
        foreach (Movement other in PlayerMagnet.FindEnemies(ctx, look.range, 30f))
        {
            if (DuelArena.Separates(transform.position, other.transform.position)) continue;
            if (other.TryGetComponent(out PlayerDisguise disguise) && disguise.IsObject) continue;   // looks like a barrel, so it isn't noticed

            // Up close they fill more of the view
            Vector3 to = other.transform.position - ctx.origin;
            Vector3 nearest = other.transform.position + Vector3.up * Mathf.Clamp(Vector3.Dot(aim * to.magnitude - to, Vector3.up), -0.9f * other.transform.lossyScale.y, 0.9f * other.transform.lossyScale.y);
            to = nearest - ctx.origin;
            float allowed = look.angle + Mathf.Atan2(0.4f * other.transform.lossyScale.x, to.magnitude) * Mathf.Rad2Deg;
            float angle = Vector3.Angle(to, aim);
            if (angle > allowed || angle >= bestAngle) continue;
            best = other;
            bestAngle = angle;
        }
        return best;
    }

    // ---------------- The player themselves ----------------

    [Rpc(SendTo.Owner)]
    private void MarkRpc(NetworkObjectReference who, float seconds)
    {
        if (ads.IsJammed || !who.TryGet(out NetworkObject player)) return;
        Mark mark = marks.Find(m => m.player == player.gameObject);
        if (mark == null) marks.Add(mark = MakeMark(player.gameObject));
        mark.until = Time.time + seconds;
    }

    // Owner: while the HUD is jammed
    public void ForgetMarks()
    {
        foreach (Mark mark in marks) mark.until = 0f;
    }

    public bool IsMarked(GameObject player) => marks.Exists(m => m.player == player);

    // Copies of everything they're made of, in the see-through material. Not on the player, or a disguise would copy them too.
    private Mark MakeMark(GameObject player)
    {
        var mark = new Mark { player = player, health = player.GetComponent<Health>(), root = new GameObject("Mark") };
        int viewmodel = LayerMask.NameToLayer("Viewmodel");
        foreach (Renderer original in player.GetComponentsInChildren<Renderer>())
        {
            if (original.gameObject.layer == viewmodel) continue;
            var copy = new GameObject(original.name);
            copy.transform.SetParent(mark.root.transform, false);

            Renderer shown;
            Mesh mesh;
            if (original is SkinnedMeshRenderer skin)
            {
                var s = copy.AddComponent<SkinnedMeshRenderer>();
                s.sharedMesh = mesh = skin.sharedMesh;
                s.bones = skin.bones;
                s.rootBone = skin.rootBone;
                s.updateWhenOffscreen = true;
                shown = s;
            }
            else if (original is MeshRenderer && original.TryGetComponent(out MeshFilter filter))
            {
                copy.AddComponent<MeshFilter>().sharedMesh = mesh = filter.sharedMesh;
                shown = copy.AddComponent<MeshRenderer>();
            }
            else { Destroy(copy); continue; }

            var materials = new Material[mesh != null ? mesh.subMeshCount : 1];
            System.Array.Fill(materials, markMaterial);
            shown.sharedMaterials = materials;
            shown.shadowCastingMode = ShadowCastingMode.Off;
            shown.receiveShadows = false;
            mark.follow.Add((copy.transform, original.transform));
        }
        return mark;
    }

    private void UpdateMarks()
    {
        for (int i = marks.Count - 1; i >= 0; i--)
        {
            Mark mark = marks[i];
            if (mark.player == null || mark.health.IsDead || Time.time >= mark.until)
            {
                Destroy(mark.root);
                marks.RemoveAt(i);
                continue;
            }
            foreach (var (copy, original) in mark.follow)
            {
                bool there = original != null && original.gameObject.activeInHierarchy;   // a gun can be put away
                if (copy.gameObject.activeSelf != there) copy.gameObject.SetActive(there);
                if (!there) continue;
                copy.SetPositionAndRotation(original.position, original.rotation);
                copy.localScale = original.lossyScale;
            }
        }
    }

    // ---------------- Every client ----------------

    private void LateUpdate()
    {
        if (!IsSpawned || !body.Applied) return;
        if (!searched) FindScope();
        UpdateMarks();
        if (look == null || !items.Ready) return;

        if (mounted.Value != shownAway && items.SetAway(ScopeHand, mounted.Value)) shownAway = mounted.Value;
        ShowOn(0, guns.BodyGun(GunHand));
        ShowOn(1, guns.ViewmodelGun(GunHand));
        UpdateGlint();
    }

    // Moves along when the gun is swapped for another one, and is put away together with it
    private void ShowOn(int view, GunView gun)
    {
        Transform wanted = mounted.Value && gun != null ? gun.transform : null;
        if (wanted == shownOn[view] && (wanted == null || shownScope[view] != null)) return;
        if (shownScope[view] != null) Destroy(shownScope[view]);
        shownOn[view] = wanted;
        if (wanted == null) return;

        GameObject scope = shownScope[view] = Instantiate(mountedPrefab, wanted);
        scope.transform.localPosition = gun.ScopePoint;
        Renderer like = gun.GetComponentInChildren<Renderer>();   // drawn by the same camera, with the same shadows
        foreach (Renderer r in scope.GetComponentsInChildren<Renderer>())
        {
            r.gameObject.layer = like.gameObject.layer;
            r.shadowCastingMode = like.shadowCastingMode;
        }
    }

    private void UpdateGlint()
    {
        float strength = 0f;
        Vector3 lens = default, viewer = default;
        bool own = NetworkObject.IsPlayerObject && IsOwner;
        bool using_ = looking.Value || (mounted.Value && playerAnimator.IsAiming(GunHand));
        Camera cam = !own && using_ && !health.IsDead ? ViewerCamera() : null;
        if (cam != null)
        {
            Transform scope = looking.Value ? items.InHand(ScopeHand) : shownScope[0] != null ? shownScope[0].transform : null;
            Transform at = scope != null ? scope.Find("Lens") : null;
            lens = at != null ? at.position : powers.EyePosition;
            viewer = cam.transform.position;
            Vector3 forward = Quaternion.Euler(net.Pitch.Value, transform.eulerAngles.y, 0f) * Vector3.forward;
            strength = Mathf.SmoothStep(0f, 1f, 1f - Vector3.Angle(viewer - lens, forward) / glintAngle);
        }

        if (strength <= 0.01f)
        {
            if (glint != null && glint.activeSelf) glint.SetActive(false);
            return;
        }
        if (glint == null) glint = Instantiate(glintPrefab);
        glint.SetActive(true);

        // Bigger far away, so it's still noticed
        Vector3 to = viewer - lens;
        float flicker = 0.85f + 0.15f * Mathf.Sin(Time.time * 9f);
        glint.transform.SetPositionAndRotation(lens + to.normalized * (0.15f * transform.lossyScale.x), Quaternion.LookRotation(-to));
        glint.transform.localScale = Vector3.one * ((0.35f + 0.15f * to.magnitude) * strength * flicker);
    }

    private static Camera ViewerCamera()
    {
        NetworkObject me = NetworkManager.Singleton.LocalClient?.PlayerObject;
        return me != null ? me.GetComponent<PlayerLook>().Camera : null;
    }
}
