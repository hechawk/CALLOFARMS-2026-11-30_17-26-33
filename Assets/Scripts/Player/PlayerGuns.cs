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
    [Tooltip("Upper arms of the third person body, tilted so the gun follows where the player looks")]
    [SerializeField] private Transform[] bodyUpperArms;

    [SerializeField, Range(0f, 85f)] private float maxAimTilt = 70f;

    private const float ReloadClipLength = 1.5f;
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

    private readonly GunView[] bodyGuns = new GunView[2];
    private readonly GunView[] viewmodelGuns = new GunView[2];
    private readonly float[] hiddenUntil = new float[2];
    private readonly float[] reloadUntil = new float[2];
    private readonly float[] tilt = new float[2];
    private readonly Quaternion[] animated = new Quaternion[2];
    private readonly Quaternion[] written = new Quaternion[2];
    private bool ready;

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        playerBody = GetComponent<PlayerBody>();
        loadout = GetComponent<PlayerLoadout>();
        playerAnimator = GetComponent<PlayerAnimator>();
        movement = GetComponent<Movement>();
        health = GetComponent<Health>();
        net.ClientEventReceived += OnPlayerEvent;
        health.Changed += OnHealthChanged;
    }

    private void OnDestroy()
    {
        net.ClientEventReceived -= OnPlayerEvent;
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
        for (int hand = 0; hand < 2; hand++)
        {
            GunView prefab = PowerController.GunIn(ArmPart(hand));
            if (prefab == null) continue;

            bodyGuns[hand] = Spawn(prefab, bodyHands[hand], hand);
            if (net.IsOwner)
            {
                // Same rules as the arms: your own body only casts a shadow, the first person copy is only drawn by its camera
                foreach (var r in bodyGuns[hand].GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
                bodyGuns[hand].HideFlash();

                viewmodelGuns[hand] = Spawn(prefab, viewmodelHands[hand], hand);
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
    }

    private GunView Spawn(GunView prefab, Transform handBone, int hand)
    {
        GunView gun = Instantiate(prefab);
        gun.AttachTo(handBone, hand, transform.lossyScale.x);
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

        // Restarting the clip on every shot keeps automatic fire kicking
        // A clip on the power replaces the hip shot. Aiming keeps its own, so the sights stay lined up.
        if (playerAnimator.IsAiming(hand)) PlayArm(hand, GunAimFire, 0.02f);
        else playerAnimator.PlayPower(slot, a => a.CrossFadeInFixedTime(GunFire, 0.02f, 1 + hand, 0f));
        bodyGuns[hand].Fire();
        if (viewmodelGuns[hand] != null) viewmodelGuns[hand].Fire();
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

        // Stretch the clip to match the power's reload time
        float speed = ReloadClipLength / Mathf.Max(0.05f, power.reloadTime);
        reloadUntil[hand] = Time.time + power.reloadTime;
        ForEach(a => a.SetFloat(ReloadSpeed[hand], speed));
        PlayArm(hand, GunReload, 0.08f);
        bodyGuns[hand].Reload(speed);
        if (viewmodelGuns[hand] != null) viewmodelGuns[hand].Reload(speed);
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

    // ---------------- Third person: point the arm where the player looks ----------------

    private void LateUpdate()
    {
        if (!ready) return;
        for (int hand = 0; hand < 2; hand++)
        {
            Transform arm = bodyUpperArms[hand];
            if (bodyGuns[hand] == null || arm == null) continue;

            // Not while reloading, casting, dead or sprinting, when the gun isn't pointing at anything
            bool pointing = !health.IsDead && hiddenUntil[hand] <= 0f && Time.time >= reloadUntil[hand] &&
                            (playerAnimator.IsAiming(hand) || playerAnimator.MoveAmount < 1.3f);
            float target = pointing ? Mathf.Clamp(net.Pitch.Value, -maxAimTilt, maxAimTilt) : 0f;
            tilt[hand] = Mathf.Lerp(tilt[hand], target, 1f - Mathf.Exp(-14f * Time.deltaTime));

            // If the animator didn't write the bone this frame (off screen), start from its last real pose so tilts never add up
            if (arm.localRotation != written[hand]) animated[hand] = arm.localRotation;
            else arm.localRotation = animated[hand];
            arm.rotation = Quaternion.AngleAxis(tilt[hand], transform.right) * arm.rotation;
            written[hand] = arm.localRotation;
        }
    }

    // ---------------- Helpers ----------------

    private BodyPart ArmPart(int hand) => hand == 0 ? loadout.leftArm : loadout.rightArm;

    private void ShowGuns(int hand, bool visible)
    {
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
