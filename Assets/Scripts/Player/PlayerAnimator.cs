using UnityEngine;
using UnityEngine.Rendering;

// Drives the third person body (what others see) and the first person arms (what the owner sees).
// Runs on every client. Walking is worked out locally from movement; casts, hits and deaths come from player events.
public class PlayerAnimator : MonoBehaviour
{
    [SerializeField] private Animator body;
    [SerializeField] private Animator viewmodel;
    [SerializeField] private ModularCharacter viewmodelCharacter;   // only active for the owner

    [Header("Power animations")]
    [Tooltip("Empty clips used by the Power 0-3 states. Each is swapped for the clip on the power in that slot.")]
    [SerializeField] private AnimationClip[] powerSlots;   // left hand first and second power, then right hand

    [Tooltip("Same idea for the Charge 0-3 and Charged 0-3 states")]
    [SerializeField] private AnimationClip[] chargeSlots;
    [SerializeField] private AnimationClip[] chargedSlots;
    [Tooltip("The pistol clips used by the gun states. Swapped for the clips on the gun being held. Must match the animators.")]
    [SerializeField] private GunAnimations gunSlots;
    [Tooltip("How arms hold an item that isn't a gun, unless the item has its own")]
    [SerializeField] private GunAnimations normalHold;
    [Tooltip("Left, right. Used when a charging power has no charging clip of its own")]
    [SerializeField] private HandAnimation[] normalCharging;

    [Header("Speeds (match Movement)")]
    [SerializeField] private float walkSpeed = 5f;
    [SerializeField] private float sprintSpeed = 10f;

    [Header("Feel")]
    [SerializeField] private float damping = 0.1f;
    [Tooltip("The clips are slower than the player moves. Higher = less foot sliding, but busier legs.")]
    [SerializeField] private float bodyPlaybackSpeed = 1.8f;
    [SerializeField] private float viewmodelPlaybackSpeed = 1.2f;

    private static readonly int MoveX = Animator.StringToHash("MoveX");
    private static readonly int MoveY = Animator.StringToHash("MoveY");
    private static readonly int Speed = Animator.StringToHash("Speed");
    private static readonly int PlaybackSpeed = Animator.StringToHash("PlaybackSpeed");

    private static readonly int Airborne = Animator.StringToHash("Airborne");
    private static readonly int Crouched = Animator.StringToHash("Crouched");
    private static readonly int Dead = Animator.StringToHash("Dead");
    private static readonly int FallBack = Animator.StringToHash("FallBack");
    private static readonly int HitX = Animator.StringToHash("HitX");
    private static readonly int HitY = Animator.StringToHash("HitY");
    private static readonly int Hit = Animator.StringToHash("Hit");
    private static readonly int CastL = Animator.StringToHash("CastL");
    private static readonly int CastR = Animator.StringToHash("CastR");

    private static readonly int AimL = Animator.StringToHash("AimL");
    private static readonly int AimR = Animator.StringToHash("AimR");

    private const float AirTime = 0.12f;   // ignore tiny drops, like walking down stairs

    private const float AutoFireGap = 0.2f;    // shots closer together than this count as automatic fire
    private const float HandOutTime = 0.75f;   // how long after a cast the hand takes to come back
    private const float PullBackTime = 0.22f;  // where in the cast clip the hand is pulled back

    private readonly float[] lastCast = { -10f, -10f };

    // Powers that fire this fast are continuous, so their clip plays through instead of restarting on every shot
    private const float ContinuousCooldown = 0.05f;
    private const float PowerBlend = 0.06f;
    private static readonly int[] PowerState =
    {
        Animator.StringToHash("Power 0"), Animator.StringToHash("Power 1"),
        Animator.StringToHash("Power 2"), Animator.StringToHash("Power 3")
    };
    private static readonly int[] ChargeState =
    {
        Animator.StringToHash("Charge 0"), Animator.StringToHash("Charge 1"),
        Animator.StringToHash("Charge 2"), Animator.StringToHash("Charge 3")
    };
    private static readonly int[] ChargedState =
    {
        Animator.StringToHash("Charged 0"), Animator.StringToHash("Charged 1"),
        Animator.StringToHash("Charged 2"), Animator.StringToHash("Charged 3")
    };
    private static readonly int[] ChargeSpeed = { Animator.StringToHash("ChargeSpeedL"), Animator.StringToHash("ChargeSpeedR") };
    private static readonly int CastState = Animator.StringToHash("Cast");
    private static readonly int EmptyState = Animator.StringToHash("Empty");
    private static readonly int HoldState = Animator.StringToHash("GunMove");   // carrying a gun or an item
    private static readonly int[] Holding = { Animator.StringToHash("GunL"), Animator.StringToHash("GunR") };
    private int chargingSlot = -1;
    private float bodyChargedAt, viewmodelChargedAt;   // when to (re)start the charged clip

    private readonly float[] bodyReplayAt = new float[4];
    private readonly float[] viewmodelReplayAt = new float[4];

    private const float LoopTime = 0.6f;       // how long one press holds a looping clip
    private readonly int[] loopSlot = new int[2];
    private readonly float[] loopUntil = new float[2];   // 0 = nothing looping

    private const float ThrowReach = 0.5f;     // how far through its clip a throw is when the pose takes over
    private const float OtherReach = 0.65f;
    private readonly bool[] itemAway = new bool[2];

    private PlayerNetwork net;
    private Health health;
    private Movement movement;
    private PlayerBody playerBody;
    private PlayerLoadout loadout;
    private Vector3 lastPosition;
    private Vector3 remoteVelocity;
    private bool partsReady;
    private bool dead;
    private float airTimer;
    private PowerController powers;
    private PlayerGuns guns;     // optional
    private PoseFlags pose;

    // Read by PlayerGuns
    public bool IsAiming(int hand) => (pose & (hand == 0 ? PoseFlags.AimLeft : PoseFlags.AimRight)) != 0;

    // True while the hand is casting, charging or playing a power's own clip that should follow the aim. Used by BodyArmAim and ViewmodelArmOffset.
    public bool IsAimingPower(int hand, Animator animator = null)
    {
        int state = ArmState(animator != null ? animator : body, hand);
        if (state == CastState) return true;
        for (int slot = hand * 2; slot < hand * 2 + 2; slot++)
        {
            if (state != PowerState[slot] && state != ChargeState[slot] && state != ChargedState[slot]) continue;
            Power power = PowerInSlot(slot);
            return power == null || power.animations == null || power.animations.followAim;
        }
        return false;
    }

    // The state the arm is in, or on its way to. Layer 1 = left, 2 = right.
    private static int ArmState(Animator animator, int hand) => ArmStateInfo(animator, hand).shortNameHash;

    private static AnimatorStateInfo ArmStateInfo(Animator animator, int hand)
    {
        int layer = 1 + hand;
        return (animator.IsInTransition(layer) ? animator.GetNextAnimatorStateInfo(layer) : animator.GetCurrentAnimatorStateInfo(layer));
    }

    // Another body that walks along with this one, see PlayerDisguise
    public Animator Double { get; set; }

    public float MoveAmount { get; private set; }   // 1 = walking, 2 = sprinting

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        movement = GetComponent<Movement>();
        playerBody = GetComponent<PlayerBody>();
        loadout = GetComponent<PlayerLoadout>();
        health = GetComponent<Health>();
        powers = GetComponent<PowerController>();
        guns = GetComponent<PlayerGuns>();
        net.Spawned += OnSpawned;
        net.ClientEventReceived += OnPlayerEvent;
        health.ServerDamaged += OnServerDamaged;
        health.Changed += OnHealthChanged;
    }

    private void OnDestroy()
    {
        net.Spawned -= OnSpawned;
        net.ClientEventReceived -= OnPlayerEvent;
        health.ServerDamaged -= OnServerDamaged;
        health.Changed -= OnHealthChanged;
    }

    private void OnSpawned()
    {
        lastPosition = transform.position;
        viewmodelCharacter.gameObject.SetActive(net.IsOwner);
        body.SetFloat(PlaybackSpeed, bodyPlaybackSpeed);
        if (net.IsOwner) viewmodel.SetFloat(PlaybackSpeed, viewmodelPlaybackSpeed);
    }

    private void Update()
    {
        if (!net.IsSpawned) return;
        if (!partsReady && playerBody.Applied) SetUpParts();

        // 1 = walking, 2 = sprinting, in the direction we're moving relative to where we face
        Vector3 local = Quaternion.Inverse(transform.rotation) * CurrentVelocity();
        float speed = new Vector2(local.x, local.z).magnitude;
        float amount = speed <= walkSpeed
            ? speed / walkSpeed
            : 1f + Mathf.Clamp01((speed - walkSpeed) / (sprintSpeed - walkSpeed));
        Vector2 move = speed > 0.01f ? new Vector2(local.x, local.z) / speed * amount : Vector2.zero;

        MoveAmount = speed > 0.01f ? amount : 0f;
        pose = CurrentPose();
        Drive(body, move, pose);
        if (Double != null) Drive(Double, move, pose & ~(PoseFlags.AimLeft | PoseFlags.AimRight));
        if (net.IsOwner) Drive(viewmodel, move, pose);

        UpdateCharged(body, false, ref bodyChargedAt);
        if (net.IsOwner) UpdateCharged(viewmodel, true, ref viewmodelChargedAt);
        for (int hand = 0; hand < 2; hand++)
        {
            UpdateLoop(hand);
            UpdateAwayPose(hand);
        }
    }

    private void Drive(Animator animator, Vector2 move, PoseFlags pose)
    {
        animator.SetFloat(MoveX, move.x, damping, Time.deltaTime);
        animator.SetFloat(MoveY, move.y, damping, Time.deltaTime);
        animator.SetFloat(Speed, move.magnitude, damping, Time.deltaTime);
        animator.SetBool(Airborne, (pose & PoseFlags.Airborne) != 0);
        animator.SetBool(Crouched, (pose & PoseFlags.Crouched) != 0);
        animator.SetBool(AimL, (pose & PoseFlags.AimLeft) != 0);
        animator.SetBool(AimR, (pose & PoseFlags.AimRight) != 0);
    }

    private PoseFlags CurrentPose()
    {
        // Same split as velocity: only the owner and server simulate, so the server tells everyone else
        if (!net.IsOwner && !net.IsServer) return net.Pose.Value;

        airTimer = movement.Grounded ? 0f : airTimer + Time.deltaTime;
        var pose = PoseFlags.None;
        if (airTimer > AirTime || (!movement.Grounded && movement.VerticalVelocity > 1f)) pose |= PoseFlags.Airborne;
        if (movement.Crouched) pose |= PoseFlags.Crouched;
        if (movement.Burrowed) pose |= PoseFlags.Burrowed;
        if (movement.Missile == MissilePhase.Rising) pose |= PoseFlags.MissileUp;
        if (movement.Missile == MissilePhase.Falling) pose |= PoseFlags.MissileDown;
        if (powers != null && powers.AimingHand == 0) pose |= PoseFlags.AimLeft;
        if (powers != null && powers.AimingHand == 1) pose |= PoseFlags.AimRight;

        if (net.IsServer && net.Pose.Value != pose) net.Pose.Value = pose;
        return pose;
    }

    // ---------------- Casts, hits and deaths ----------------

    private void OnServerDamaged(DamageInfo info, bool lethal)
    {
        // Points from the player towards where the damage came from
        Vector3 from = info.hitPoint - transform.position;
        from.y = 0f;
        from = from.sqrMagnitude > 0.0001f ? from.normalized : transform.forward;
        net.BroadcastEvent(PlayerEvent.Damaged, new Vector3(from.x, lethal ? 1f : 0f, from.z));
    }

    private void OnPlayerEvent(PlayerEvent e, Vector3 data)
    {
        if (e == PlayerEvent.ShotFired)
        {
            int slot = Mathf.RoundToInt(data.x);
            chargingSlot = -1;
            if (guns != null && !dead && guns.HandleShot(slot)) return;   // a gun fired instead of a cast
            PlayPower(slot, NormalCast(slot / 2));   // slots 0-1 are the left hand, 2-3 the right
        }
        else if (e == PlayerEvent.ChargeStarted) StartCharge(Mathf.RoundToInt(data.x));
        else if (e == PlayerEvent.ChargeCancelled) StopCharge();
        else if (e == PlayerEvent.Damaged)
        {
            Vector3 from = Quaternion.Inverse(transform.rotation) * new Vector3(data.x, 0f, data.z);
            if (data.y > 0.5f)
            {
                SetDead(true, from.z > 0f);   // shot from the front = fall backwards
            }
            else if (!dead)
            {
                ForEach(a => { a.SetFloat(HitX, from.x); a.SetFloat(HitY, from.z); });
                Trigger(Hit);
            }
        }
    }

    private void StartCharge(int slot)
    {
        if (dead) return;
        chargingSlot = slot;
        Power power = PowerInSlot(slot);
        if (power == null) return;

        bodyChargedAt = viewmodelChargedAt = Time.time + power.chargeTime;
        PlayCharging(body, false, slot, power);
        if (net.IsOwner) PlayCharging(viewmodel, true, slot, power);
    }

    private void PlayCharging(Animator animator, bool firstPerson, int slot, Power power)
    {
        AnimationClip clip = ChargingClip(power, slot / 2, firstPerson);
        if (clip == null) return;
        animator.SetFloat(ChargeSpeed[slot / 2], clip.length / Mathf.Max(0.05f, power.chargeTime));   // finishes just as it's full
        animator.CrossFadeInFixedTime(ChargeState[slot], 0.08f, 1 + slot / 2, 0f);
    }

    // Plays the charged clip over and over, even if it isn't set to loop
    private void UpdateCharged(Animator animator, bool firstPerson, ref float playAt)
    {
        if (chargingSlot < 0 || Time.time < playAt) return;
        Power power = PowerInSlot(chargingSlot);
        AnimationClip clip = power != null ? power.ChargedAnimation(chargingSlot / 2, firstPerson) : null;
        playAt = clip == null || clip.isLooping ? float.MaxValue : Time.time + clip.length;
        if (clip != null) animator.CrossFadeInFixedTime(ChargedState[chargingSlot], 0.05f, 1 + chargingSlot / 2, 0f);
    }

    private void StopCharge()
    {
        if (chargingSlot < 0) return;
        int hand = chargingSlot / 2;
        chargingSlot = -1;
        ForEach(a => Rest(a, hand));
    }

    // Lowers the arm, or goes back to carrying whatever is in the hand
    private static void Rest(Animator animator, int hand) =>
        animator.CrossFadeInFixedTime(animator.GetBool(Holding[hand]) ? HoldState : EmptyState, 0.15f, 1 + hand);

    private AnimationClip ChargingClip(Power power, int hand, bool firstPerson)
    {
        AnimationClip clip = power.ChargingAnimation(hand, firstPerson);
        if (clip != null || power.gunPrefab != null) return clip;   // the bare hand wind-up wouldn't suit a gun
        return firstPerson ? normalCharging[hand].firstPerson : normalCharging[hand].thirdPerson;
    }

    // Plays the clips set on the power. Where it has none, plays normal instead.
    public void PlayPower(int slot, System.Action<Animator> normal)
    {
        if (dead) return;
        PlayPower(body, false, slot, bodyReplayAt, normal);
        if (net.IsOwner) PlayPower(viewmodel, true, slot, viewmodelReplayAt, normal);
    }

    private void PlayPower(Animator animator, bool firstPerson, int slot, float[] replayAt, System.Action<Animator> normal)
    {
        int hand = slot / 2;
        Power power = PowerInSlot(slot);
        AnimationClip clip = power != null ? power.UseAnimation(hand, firstPerson) : null;
        if (clip == null) { normal(animator); return; }

        if (clip.isLooping)
        {
            loopSlot[hand] = slot;
            loopUntil[hand] = Time.time + LoopTimeOf(power);
            if (ArmState(animator, hand) != PowerState[slot]) animator.CrossFadeInFixedTime(PowerState[slot], 0.1f, 1 + hand, power.AnimationStart);
            return;
        }

        if (power.cooldown < ContinuousCooldown && Time.time < replayAt[slot]) return;
        float start = Mathf.Min(power.AnimationStart, clip.length * 0.8f);
        replayAt[slot] = Time.time + (clip.length - start) * 0.85f;   // just before the state blends out
        animator.CrossFadeInFixedTime(PowerState[slot], PowerBlend, 1 + hand, start);
    }

    // Held powers fire again and again, so the clip only has to last until the next shot
    private static float LoopTimeOf(Power power) => power.trigger == TriggerMode.Hold ? power.cooldown + 0.2f : LoopTime;

    // Keeps a looping clip going while the power is used, then lowers the arm
    private void UpdateLoop(int hand)
    {
        if (loopUntil[hand] <= 0f) return;
        int layer = 1 + hand, state = PowerState[loopSlot[hand]];
        bool finished = Time.time >= loopUntil[hand];
        if (finished) loopUntil[hand] = 0f;

        ForEach(a =>
        {
            if (ArmState(a, hand) != state) return;   // something else has taken over the arm
            if (finished) Rest(a, hand);
            else if (!a.IsInTransition(layer) && a.GetCurrentAnimatorStateInfo(layer).normalizedTime > 0.8f)
                a.CrossFadeInFixedTime(state, 0.1f, layer, 0f);   // the state leaves by itself near the end of the clip
        });
    }

    // Called by PlayerHeldItems when the item leaves the hand for a while, and when it's back
    public void SetItemAway(int hand, bool away)
    {
        itemAway[hand] = away;
        int slot = AwaySlot(hand);
        if (away || slot < 0) return;
        ForEach(a => { if (ArmState(a, hand) == ChargedState[slot]) Rest(a, hand); });
    }

    // Takes over from the throw once the arm is stretched out, and from other powers before they lower it
    private void UpdateAwayPose(int hand)
    {
        int slot = itemAway[hand] && !dead ? AwaySlot(hand) : -1;
        if (slot < 0) return;
        ForEach(a =>
        {
            AnimatorStateInfo state = ArmStateInfo(a, hand);
            bool threw = state.shortNameHash == PowerState[slot] && state.normalizedTime > ThrowReach;
            bool usedOther = state.shortNameHash == PowerState[slot ^ 1] && state.normalizedTime > OtherReach;
            if (threw || usedOther || state.shortNameHash == EmptyState) a.CrossFadeInFixedTime(ChargedState[slot], 0.2f, 1 + hand, 0f);
        });
    }

    // The pose borrows the Charged state of a power that doesn't charge. -1 = no pose.
    private int AwaySlot(int hand)
    {
        HeldItem item = PlayerHeldItems.ItemOn(hand == 0 ? loadout.leftArm : loadout.rightArm);
        if (item == null || item.AwayPose.Get(hand, false) == null || item.AwayPose.Get(hand, true) == null) return -1;
        for (int slot = hand * 2; slot < hand * 2 + 2; slot++)
        {
            Power power = PowerInSlot(slot);
            if (power != null && power.trigger != TriggerMode.Charge) return slot;
        }
        return -1;
    }

    // How long the hand is busy when this power is used, or 0 if it uses the normal animation
    public float PowerAnimationTime(int slot)
    {
        Power power = PowerInSlot(slot);
        AnimationClip clip = power != null ? power.UseAnimation(slot / 2, net.IsOwner) : null;
        if (clip == null) return 0f;
        return clip.isLooping ? LoopTimeOf(power) : Mathf.Max(0.1f, clip.length * 0.9f - power.AnimationStart);
    }

    private Power PowerInSlot(int slot) => PowerController.PowerAt(slot < 2 ? loadout.leftArm : loadout.rightArm, slot % 2);

    private GunAnimations GunIn(int hand)
    {
        BodyPart arm = hand == 0 ? loadout.leftArm : loadout.rightArm;
        GunView gun = PowerController.GunIn(arm);
        if (gun != null) return gun.Animations;

        HeldItem item = PlayerHeldItems.ItemOn(arm);
        if (item == null) return null;
        return item.Animations != null ? item.Animations : normalHold;
    }

    public float GunReloadLength(int hand, bool firstPerson)
    {
        GunAnimations gun = GunIn(hand);
        AnimationClip clip = gun != null ? gun.reload.Get(hand, firstPerson) : null;
        return (clip != null ? clip : gunSlots.reload.Get(hand, firstPerson)).length;
    }

    // Gives this player their own copy of the animator, with the clips from their powers in it
    private void UsePowerClips(Animator animator, bool firstPerson)
    {
        var clips = new AnimatorOverrideController(animator.runtimeAnimatorController);
        bool any = false;
        for (int slot = 0; slot < powerSlots.Length; slot++)
        {
            Power power = PowerInSlot(slot);
            if (power == null) continue;
            Swap(powerSlots[slot], power.UseAnimation(slot / 2, firstPerson));
            if (power.trigger != TriggerMode.Charge) continue;
            Swap(chargeSlots[slot], ChargingClip(power, slot / 2, firstPerson));
            Swap(chargedSlots[slot], power.ChargedAnimation(slot / 2, firstPerson));
        }

        for (int hand = 0; hand < 2; hand++)
        {
            int away = AwaySlot(hand);
            if (away >= 0) Swap(chargedSlots[away], PlayerHeldItems.ItemOn(hand == 0 ? loadout.leftArm : loadout.rightArm).AwayPose.Get(hand, firstPerson));

            GunAnimations gun = GunIn(hand);
            if (gun == null) continue;
            AnimationClip[] from = gunSlots.Clips(hand, firstPerson), to = gun.Clips(hand, firstPerson);
            for (int i = 0; i < from.Length; i++) Swap(from[i], to[i]);
        }

        void Swap(AnimationClip placeholder, AnimationClip clip)
        {
            if (clip == null) return;
            clips[placeholder] = clip;
            any = true;
        }
        if (!any) return;

        animator.runtimeAnimatorController = clips;   // this resets the animator's parameters
        animator.SetFloat(PlaybackSpeed, firstPerson ? viewmodelPlaybackSpeed : bodyPlaybackSpeed);
    }

    private System.Action<Animator> NormalCast(int hand)
    {

        float sinceLast = Time.time - lastCast[hand];
        lastCast[hand] = Time.time;

        // The hand is still out from the last cast, so restarting there would barely move it.
        // Pull it back first so every shot is visible. Automatic fire just keeps the hand out.
        if (sinceLast > AutoFireGap && sinceLast < HandOutTime)
            return a => a.CrossFadeInFixedTime("Cast", 0.05f, 1 + hand, PullBackTime);   // layer 1 = left, 2 = right
        return a => a.SetTrigger(hand == 0 ? CastL : CastR);
    }

    private void OnHealthChanged(int previous, int current)
    {
        if (dead && current > 0) SetDead(false, false);   // respawned
    }

    private void SetDead(bool value, bool fallBack)
    {
        if (value) StopCharge();
        dead = value;
        ForEach(a =>
        {
            a.SetBool(Dead, value);
            a.SetFloat(FallBack, fallBack ? 1f : 0f);
            for (int i = 1; i < a.layerCount; i++) a.SetLayerWeight(i, value ? 0f : 1f);   // no casting while dead
        });
    }

    private void Trigger(int trigger)
    {
        if (!dead) ForEach(a => a.SetTrigger(trigger));
    }

    private void ForEach(System.Action<Animator> action)
    {
        action(body);
        if (net.IsOwner) action(viewmodel);
    }

    private Vector3 CurrentVelocity()
    {
        // The owner and the server simulate movement. Everyone else only sees the position change.
        if (net.IsOwner || net.IsServer) return movement.HorizontalVelocity;
        if (Time.deltaTime <= 0f) return remoteVelocity;

        Vector3 v = (transform.position - lastPosition) / Time.deltaTime;
        lastPosition = transform.position;
        v.y = 0f;
        if (v.magnitude > sprintSpeed * 3f) v = Vector3.zero;   // teleported or respawned
        remoteVelocity = Vector3.Lerp(remoteVelocity, v, 1f - Mathf.Exp(-15f * Time.deltaTime));
        return remoteVelocity;
    }

    // Runs once the loadout's parts have been attached to the body
    private void SetUpParts()
    {
        partsReady = true;
        UsePowerClips(body, false);
        if (!net.IsOwner) return;
        UsePowerClips(viewmodel, true);

        // Your own body would block the camera, so keep only its shadow
        foreach (var r in GetComponentsInChildren<Renderer>(true))
            if (!r.transform.IsChildOf(viewmodelCharacter.transform)) r.shadowCastingMode = ShadowCastingMode.ShadowsOnly;

        viewmodelCharacter.SetPart(loadout.leftArm, BodyComponent.LeftArm);
        viewmodelCharacter.SetPart(loadout.rightArm, BodyComponent.RightArm);
        foreach (var r in viewmodelCharacter.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            r.gameObject.layer = viewmodelCharacter.gameObject.layer;   // drawn by the viewmodel camera only
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.updateWhenOffscreen = true;
        }
    }
}
