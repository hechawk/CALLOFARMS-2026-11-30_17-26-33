using Unity.Netcode;
using UnityEngine;

// The Lightsaber: blocking, holding someone with the force, and whether it's been thrown. The server decides.
// Does nothing for players without one.
[DefaultExecutionOrder(106)]   // after PlayerHeldItems
public class PlayerSaber : NetworkBehaviour
{
    [Tooltip("Around someone who is held with the force. Set it to loop.")]
    [SerializeField] private ParticleSystem forceLook;

    private readonly NetworkVariable<NetworkObjectReference> heldPlayer = new();

    private PlayerNetwork net;
    private Movement movement;
    private Health health;
    private PlayerDisarm disarm;
    private PowerController powers;
    private SizeModifiable size;

    // Server only
    private Vector3 aim = Vector3.forward;
    private SaberBlockEffect block;
    private int blockSlot;
    private float sparkedAt;
    private ForceGrabEffect grab;
    private int grabSlot;
    private Movement held;
    private Health heldHealth;
    private float heldUntil, poseAt;

    private ParticleSystem look;

    private const float SparkGap = 0.08f;
    private const float PoseGap = 0.4f;   // the arm stays out as long as its clip is asked for again

    public int Hand => 1;
    public ThrownSaber Thrown { get; set; }   // server only, null while it's in the hand
    public bool InHand => Thrown == null && !disarm.IsTaken(Hand);
    public bool ServerBlocking { get; private set; }
    public bool ServerHolding => held != null;

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        movement = GetComponent<Movement>();
        health = GetComponent<Health>();
        disarm = GetComponent<PlayerDisarm>();
        powers = GetComponent<PowerController>();
        size = GetComponent<SizeModifiable>();
        net.ServerInputProcessed += OnServerInput;
    }

    public override void OnDestroy()
    {
        net.ServerInputProcessed -= OnServerInput;
        if (look != null) Destroy(look.gameObject);
        base.OnDestroy();
    }

    public override void OnNetworkDespawn()
    {
        if (IsServer) LetGo(false);
    }

    private void OnServerInput(InputPayload input)
    {
        aim = Quaternion.Euler(Mathf.Clamp(input.pitch, -85f, 85f), input.yaw, 0f) * Vector3.forward;
        if (ServerBlocking && !input.buttons.Has(blockSlot % 2 == 0 ? Buttons.LeftClick : Buttons.RightClick)) StopBlocking();
    }

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned) return;
        if (ServerBlocking && (health.IsDead || !movement.CanAct || !InHand)) StopBlocking();
        if (grab != null) Hold();
    }

    // ---------------- Server: blocking ----------------

    public bool ServerBlock(SaberBlockEffect effect, int slot)
    {
        if (!InHand || !movement.CanAct || health.IsDead) return false;
        block = effect;
        blockSlot = slot;
        ServerBlocking = true;
        movement.ServerSetSlowed(effect.walkSpeed);
        return true;
    }

    private void StopBlocking()
    {
        ServerBlocking = false;
        movement.ServerSetSlowed(1f);
    }

    // True if the lightsaber is in the way of a shot from there
    public bool ServerDeflects(Vector3 from)
    {
        if (!ServerBlocking) return false;
        Vector3 to = from - powers.EyePosition;
        if (to.sqrMagnitude > 0.01f && Vector3.Angle(to, aim) > block.coverAngle) return false;
        if (Time.time >= sparkedAt + SparkGap)
        {
            sparkedAt = Time.time;
            net.BroadcastEvent(PlayerEvent.Blocked, powers.EyePosition + aim * (0.7f * transform.lossyScale.x));   // PlayerShield shows the sparks
        }
        return true;
    }

    // ---------------- Server: the force ----------------

    public void ServerGrab(ForceGrabEffect effect, PowerContext ctx)
    {
        Movement best = null;
        float bestAngle = float.MaxValue;
        foreach (Movement enemy in PlayerMagnet.FindEnemies(ctx, effect.range * ctx.UserSize, effect.angle))
        {
            float angle = Vector3.Angle(enemy.transform.position - ctx.origin, ctx.aim);
            if (angle >= bestAngle || enemy.Waiting || DuelArena.Separates(transform.position, enemy.transform.position)) continue;
            best = enemy;
            bestAngle = angle;
        }
        if (best == null || !best.ServerPull(this, best.transform.position, effect.speed)) return;

        if (best.TryGetComponent(out PlayerDisguise disguise)) disguise.ServerReveal();
        grab = effect;
        grabSlot = ctx.slot;
        held = best;
        heldHealth = best.GetComponent<Health>();
        heldUntil = Time.time + effect.holdTime;
        poseAt = Time.time + PoseGap;
        heldPlayer.Value = best.GetComponent<NetworkObject>();
        net.BroadcastEvent(PlayerEvent.Hit, best.transform.position);   // hit marker
    }

    // False if there's nobody to throw
    public bool ServerThrowHeld(Vector3 way)
    {
        if (held == null) return false;
        Movement thrown = held;
        float weight = Mathf.Clamp(Mathf.Sqrt(size.Current.Value / thrown.GetComponent<SizeModifiable>().Current.Value), 0.5f, 1.8f);
        Vector3 velocity = (way * grab.throwSpeed + Vector3.up * grab.throwUp) * weight;
        LetGo(false);   // using the power starts the cooldown already
        thrown.ServerLaunch(velocity);
        return true;
    }

    private void Hold()
    {
        if (movement.Stopped) { heldUntil += Time.fixedDeltaTime; return; }

        // They can still shoot, so dying, or being carried off, ends it
        bool lost = held == null || heldHealth.IsDead || held.Transformed || held.Waiting || health.IsDead || !movement.CanAct
            || Vector3.Distance(held.transform.position, transform.position) > grab.range * size.Current.Value + 6f;
        if (lost || Time.time >= heldUntil) { LetGo(true); return; }

        Vector3 spot = powers.EyePosition + aim * (grab.holdDistance * Mathf.Max(1f, size.Current.Value));
        float speed = Mathf.Clamp(Vector3.Distance(held.transform.position, spot) * 6f, 1f, grab.speed);
        if (!held.ServerPull(this, spot, speed)) { LetGo(true); return; }

        if (Time.time < poseAt) return;
        poseAt = Time.time + PoseGap;
        net.BroadcastEvent(PlayerEvent.ShotFired, new Vector3(grabSlot, 0f, 0f));
    }

    private void LetGo(bool startCooldown)
    {
        if (grab == null) return;
        if (held != null) held.ServerStopPull(this);
        held = null;
        heldHealth = null;
        grab = null;
        if (IsSpawned) heldPlayer.Value = default;
        if (startCooldown) powers.ServerStartCooldown(grabSlot);
    }

    // ---------------- Every client ----------------

    private void LateUpdate()
    {
        if (!IsSpawned || forceLook == null) return;
        bool on = heldPlayer.Value.TryGet(out NetworkObject player);
        if (on)
        {
            if (look == null) look = Instantiate(forceLook);
            look.transform.position = player.transform.position;
            look.transform.localScale = Vector3.one * player.transform.lossyScale.x;
            if (!look.isPlaying) look.Play();
        }
        else if (look != null && look.isPlaying) look.Stop();
    }
}
