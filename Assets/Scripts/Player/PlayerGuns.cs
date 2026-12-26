using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Puts a gun in each hand whose arm has a power with a gun prefab, and plays the gun animations.
// Runs on every client. PlayerAnimator asks it first, so hands without a gun keep using the cast animations.
[DefaultExecutionOrder(100)]   // after PlayerAnimator
public class PlayerGuns : MonoBehaviour
{
    [SerializeField] private Animator body;
    [SerializeField] private Animator viewmodel;

    [Header("Left, right")]
    [SerializeField] private Transform[] bodyHands;
    [SerializeField] private Transform[] viewmodelHands;

    private const float FiringTime = 0.4f;   // keeps the gun up between shots while sprinting
    private const float AimedKick = 0.7f;
    private const float CastTime = 0.92f;   // how long the hand is busy when an arm with a gun casts another power

    private static readonly int[] HasGun = { Animator.StringToHash("GunL"), Animator.StringToHash("GunR") };
    private static readonly int[] ReloadSpeed = { Animator.StringToHash("ReloadSpeedL"), Animator.StringToHash("ReloadSpeedR") };
    private static readonly int GunFire = Animator.StringToHash("GunFire");
    private static readonly int GunAimFire = Animator.StringToHash("GunAimFire");
    private static readonly int GunEmpty = Animator.StringToHash("GunEmpty");
    private static readonly int GunReload = Animator.StringToHash("GunReload");
    private static readonly int GunDraw = Animator.StringToHash("GunDraw");

    private PlayerNetwork net;
    private PlayerBody playerBody;
    private PlayerLoadout loadout;
    private PlayerAnimator playerAnimator;
    private Movement movement;
    private Health health;
    private PlayerLook look;
    private PlayerSmoke smoke;

    private readonly GunView[] bodyGuns = new GunView[2];
    private readonly GunView[] viewmodelGuns = new GunView[2];
    private readonly float[] hiddenUntil = new float[2];
    private readonly float[] reloadUntil = new float[2];
    private readonly float[] firingUntil = new float[2];
    private readonly bool[] taken = new bool[2];
    private readonly float[] gunSizes = { 1f, 1f };
    private bool ready;
    private PowerBeams beams;
    private readonly List<(BulletTracer prefab, BulletTracer copy)> tracers = new();   // reused

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        playerBody = GetComponent<PlayerBody>();
        loadout = GetComponent<PlayerLoadout>();
        playerAnimator = GetComponent<PlayerAnimator>();
        movement = GetComponent<Movement>();
        health = GetComponent<Health>();
        look = GetComponent<PlayerLook>();
        smoke = GetComponent<PlayerSmoke>();
        beams = GetComponent<PowerBeams>();
        net.ClientEventReceived += OnPlayerEvent;
        net.BulletsFired += OnBulletsFired;
        net.BeamFired += OnBeamFired;
        health.Changed += OnHealthChanged;
    }

    private void OnDestroy()
    {
        net.ClientEventReceived -= OnPlayerEvent;
        net.BulletsFired -= OnBulletsFired;
        net.BeamFired -= OnBeamFired;
        foreach (var t in tracers)
            if (t.copy != null) Destroy(t.copy.gameObject);
        health.Changed -= OnHealthChanged;
    }

    private void Update()
    {
        if (!net.IsSpawned) return;
        if (!ready && playerBody.Applied) Equip();

        // The gun is put away while its hand casts something else
        for (int hand = 0; hand < 2; hand++)
        {
            if (hiddenUntil[hand] <= 0f || Time.time < hiddenUntil[hand]) continue;
            hiddenUntil[hand] = 0f;
            ShowGuns(hand, true);
            PlayArm(hand, GunDraw, 0.05f);
        }
    }

    private void Equip()
    {
        ready = true;
        for (int hand = 0; hand < 2; hand++) Equip(hand);
    }

    // The arm's gun changed. gunSize: compared to the player.
    public void Swap(int hand, float gunSize)
    {
        gunSizes[hand] = gunSize;
        if (!ready) return;
        if (bodyGuns[hand] != null) Destroy(bodyGuns[hand].gameObject);
        if (viewmodelGuns[hand] != null) Destroy(viewmodelGuns[hand].gameObject);
        bodyGuns[hand] = viewmodelGuns[hand] = null;
        hiddenUntil[hand] = reloadUntil[hand] = 0f;
        Equip(hand);
        if (taken[hand]) ShowGuns(hand, false);
    }

    private void Equip(int hand)
    {
        GunView prefab = PowerController.GunIn(ArmPart(hand));
        if (prefab == null) return;

        bodyGuns[hand] = Spawn(prefab, bodyHands[hand], hand);
        if (net.IsOwner)
        {
            // Same rules as the arms: your own body only casts a shadow, the first person copy is only drawn by its camera
            foreach (var r in bodyGuns[hand].GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            bodyGuns[hand].HideFlash();

            viewmodelGuns[hand] = Spawn(prefab, viewmodelHands[hand], hand);
            viewmodelGuns[hand].HideStock();
            foreach (var r in viewmodelGuns[hand].GetComponentsInChildren<Renderer>(true))
            {
                r.gameObject.layer = viewmodel.gameObject.layer;
                r.shadowCastingMode = ShadowCastingMode.Off;
                if (r is SkinnedMeshRenderer skinned) skinned.updateWhenOffscreen = true;
            }
        }

        ForEach(a => a.SetBool(HasGun[hand], true));
        PlayArm(hand, GunDraw, 0f);
    }

    private GunView Spawn(GunView prefab, Transform handBone, int hand)
    {
        GunView gun = Instantiate(prefab);
        gun.AttachTo(handBone, hand, transform.lossyScale.x, gunSizes[hand]);
        return gun;
    }

    // ---------------- Events ----------------

    // Returns false if this shot didn't come from a gun, so the caller plays the normal cast
    public bool HandleShot(int slot)
    {
        int hand = slot / 2;
        if (bodyGuns[hand] == null) return false;

        Power power = PowerController.PowerAt(ArmPart(hand), slot % 2);
        if (power == null || power.gunPrefab == null)
        {
            float busy = playerAnimator.PowerAnimationTime(slot);
            hiddenUntil[hand] = Time.time + (busy > 0f ? busy : CastTime);
            ShowGuns(hand, false);
            return false;
        }

        firingUntil[hand] = Time.time + FiringTime;

        // Restarting the clip on every shot keeps automatic fire kicking
        // A clip on the power replaces the hip shot. Aiming keeps its own, so the sights stay lined up.
        if (playerAnimator.IsAiming(hand)) PlayArm(hand, GunAimFire, 0.02f);
        else playerAnimator.PlayPower(slot, a => a.CrossFadeInFixedTime(GunFire, 0.02f, 1 + hand, 0f));
        bodyGuns[hand].Fire();
        if (viewmodelGuns[hand] != null) viewmodelGuns[hand].Fire();
        if (net.IsOwner) look.Kick(bodyGuns[hand].Kick * ((playerAnimator.IsAiming(hand) ? AimedKick : 1f) * smoke.KickShare));
        return true;
    }

    private void OnPlayerEvent(PlayerEvent e, Vector3 data)
    {
        if (e != PlayerEvent.ReloadStarted && e != PlayerEvent.DryFired &&
            e != PlayerEvent.ChargeStarted && e != PlayerEvent.ChargeCancelled) return;

        int slot = Mathf.RoundToInt(data.x), hand = slot / 2;
        Power power = PowerController.PowerAt(ArmPart(hand), slot % 2);

        if (e == PlayerEvent.ChargeStarted || e == PlayerEvent.ChargeCancelled)
        {
            // Put the gun away while its hand charges something else. The shot itself sets when it comes back.
            if (bodyGuns[hand] == null || power == null || power.gunPrefab != null) return;
            bool charging = e == PlayerEvent.ChargeStarted;
            hiddenUntil[hand] = charging ? float.MaxValue : Time.time + 0.01f;
            if (charging) ShowGuns(hand, false);
            return;
        }

        if (bodyGuns[hand] == null || health.IsDead || power == null || power.gunPrefab == null) return;

        if (e == PlayerEvent.DryFired)
        {
            PlayArm(hand, GunEmpty, 0.02f);
            bodyGuns[hand].DryFire();
            if (viewmodelGuns[hand] != null) viewmodelGuns[hand].DryFire();
            return;
        }

        // Stretch the clips to match the power's reload time
        float seconds = Mathf.Max(0.05f, power.reloadTime);
        reloadUntil[hand] = Time.time + power.reloadTime;
        body.SetFloat(ReloadSpeed[hand], playerAnimator.GunReloadLength(hand, false) / seconds);
        if (net.IsOwner) viewmodel.SetFloat(ReloadSpeed[hand], playerAnimator.GunReloadLength(hand, true) / seconds);
        PlayArm(hand, GunReload, 0.08f);
        bodyGuns[hand].Reload(seconds);
        if (viewmodelGuns[hand] != null) viewmodelGuns[hand].Reload(seconds);
    }

    // Keeps a gun with a beam pointing at its target
    private void OnBeamFired(int slot, Vector3 end, bool friendly) => firingUntil[slot / 2] = Time.time + FiringTime;

    private void OnBulletsFired(int slot, Vector3[] ends)
    {
        int hand = slot / 2;
        GunView gun = bodyGuns[hand];
        if (gun == null || gun.Tracer == null) return;
        foreach (Vector3 end in ends) NextTracer(gun.Tracer).Fire(() => MuzzlePosition(hand), end, transform.lossyScale.x);
    }

    public Vector3 MuzzlePosition(int hand) => beams.SeesViewmodel && viewmodelGuns[hand] != null
        ? beams.InView(viewmodelGuns[hand].Muzzle.position)
        : bodyGuns[hand].Muzzle.position;

    private BulletTracer NextTracer(BulletTracer prefab)
    {
        foreach (var t in tracers)
            if (t.prefab == prefab && !t.copy.gameObject.activeSelf) return t.copy;
        var copy = Instantiate(prefab);
        tracers.Add((prefab, copy));
        return copy;
    }

    private void OnHealthChanged(int previous, int current)
    {
        if (previous > 0 || current <= 0) return;   // only on respawn
        for (int hand = 0; hand < 2; hand++)
        {
            if (bodyGuns[hand] == null) continue;
            hiddenUntil[hand] = reloadUntil[hand] = 0f;
            ShowGuns(hand, false);   // off and on again, so a half finished reload is cleared
            ShowGuns(hand, true);
            PlayArm(hand, GunDraw, 0f);
        }
    }

    // The gun this arm has, as others see it, or null. Also while it's put away for a cast.
    public Transform InHand(int hand) => ready && bodyGuns[hand] != null && !taken[hand] ? bodyGuns[hand].transform : null;

    // The gun in a hand, or null. -1 = no hand.
    public GunView Held(int hand) => hand < 0 || taken[hand] ? null : bodyGuns[hand];

    // Also while they're put away
    public GunView BodyGun(int hand) => bodyGuns[hand];
    public GunView ViewmodelGun(int hand) => viewmodelGuns[hand];

    // Pulled out of the hand by a magnet
    public void SetTaken(int hand, bool value)
    {
        if (taken[hand] == value) return;
        taken[hand] = value;
        if (bodyGuns[hand] == null) return;
        ShowGuns(hand, !value);
        ForEach(a => a.SetBool(HasGun[hand], !value));
        if (!value) PlayArm(hand, GunDraw, 0.05f);
    }

    // Read by BodyArmAim. Not while reloading, casting or sprinting, when the gun isn't pointing at anything.
    public bool IsPointing(int hand) =>
        bodyGuns[hand] != null && !taken[hand] && hiddenUntil[hand] <= 0f && Time.time >= reloadUntil[hand] &&
        (playerAnimator.IsAiming(hand) || playerAnimator.MoveAmount < 1.3f || Time.time < firingUntil[hand]);

    // ---------------- Helpers ----------------

    private BodyPart ArmPart(int hand) => hand == 0 ? loadout.leftArm : loadout.rightArm;

    private void ShowGuns(int hand, bool visible)
    {
        visible &= !taken[hand];
        if (bodyGuns[hand] != null) bodyGuns[hand].Show(visible);
        if (viewmodelGuns[hand] != null) viewmodelGuns[hand].Show(visible);
    }

    // Layer 1 = left arm, 2 = right arm, the same layers the casts use
    private void PlayArm(int hand, int state, float blend) => ForEach(a => a.CrossFadeInFixedTime(state, blend, 1 + hand, 0f));

    private void ForEach(System.Action<Animator> action)
    {
        action(body);
        if (net.IsOwner) action(viewmodel);
    }
}
