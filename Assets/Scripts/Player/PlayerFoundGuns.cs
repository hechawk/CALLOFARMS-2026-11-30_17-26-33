using System;
using Unity.Netcode;
using UnityEngine;

// Lets a Gun-Gun hold a gun that was picked up. The arm then works like that gun's own arm, with one magazine:
// left click shoots, holding right click aims, and a quick right click throws it away.
public class PlayerFoundGuns : NetworkBehaviour
{
    private struct Held : INetworkSerializable, IEquatable<Held>
    {
        public byte gun;       // place in the list + 1, 0 = none
        public float size;     // compared to the player

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref gun);
            s.SerializeValue(ref size);
        }

        public bool Equals(Held o) => gun == o.gun && size == o.size;
    }

    [SerializeField] private GunThrowEffect settings;
    [Tooltip("A right click shorter than this throws the gun away. Longer is aiming.")]
    [SerializeField] private float tapTime = 0.2f;
    [Tooltip("Seconds after the last shot until an empty gun is thrown away")]
    [SerializeField] private float emptyTime = 0.35f;

    private readonly NetworkVariable<Held> left = new(), right = new();

    private PlayerNetwork net;
    private PlayerBody body;
    private PlayerLoadout loadout;
    private PlayerGuns guns;
    private PlayerLook look;
    private PowerController powers;
    private PlayerDisarm disarm;
    private Movement movement;
    private Health health;
    private SizeModifiable size;

    private readonly Held[] shown = new Held[2];
    private readonly BodyPart[] ownArm = new BodyPart[2];   // while another one stands in for it

    // Server only
    private readonly float[] pressed = { -1f, -1f };        // seconds right click has been down, -1 = doesn't count
    private readonly float[] emptyFor = new float[2];
    private Buttons before;
    private Vector3 aim = Vector3.forward;

    public event Action Changed;   // a gun was picked up or thrown away

    private NetworkVariable<Held> State(int hand) => hand == 0 ? left : right;
    public bool Has(int hand) => State(hand).Value.gun > 0;

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        body = GetComponent<PlayerBody>();
        loadout = GetComponent<PlayerLoadout>();
        guns = GetComponent<PlayerGuns>();
        look = GetComponent<PlayerLook>();
        powers = GetComponent<PowerController>();
        disarm = GetComponent<PlayerDisarm>();
        movement = GetComponent<Movement>();
        health = GetComponent<Health>();
        size = GetComponent<SizeModifiable>();
        net.ServerInputProcessed += OnServerInput;
    }

    public override void OnDestroy()
    {
        net.ServerInputProcessed -= OnServerInput;
        for (int hand = 0; hand < 2; hand++)
            if (ownArm[hand] != null) Destroy(Arm(hand));
        base.OnDestroy();
    }

    // ---------------- Server ----------------

    public void ServerPickUp(int hand, FoundGun gun)
    {
        if (!IsServer || Has(hand)) return;
        var held = new Held { gun = (byte)(gun.Index + 1), size = Mathf.Clamp(gun.Size / size.Current.Value, 0.25f, 4f) };
        State(hand).Value = held;
        int ammo = gun.Ammo;
        gun.NetworkObject.Despawn();

        pressed[hand] = -1f;   // this click was for picking it up
        emptyFor[hand] = 0f;
        Show(hand);
        powers.ServerHoldGun(hand, settings.guns[held.gun - 1], ammo, held.size);
    }

    private void ServerThrowAway(int hand)
    {
        Held held = State(hand).Value;
        int ammo = hand == 0 ? net.AmmoLeft.Value : net.AmmoRight.Value;
        float mySize = size.Current.Value;

        State(hand).Value = default;
        Show(hand);
        powers.ServerPutGunAway(hand);

        var at = new PowerContext { net = net, origin = powers.EyePosition, aim = aim, slot = hand * 2 };
        SpawnProjectileEffect.MoveToHand(at);
        Vector3 toss = health.IsDead ? Vector3.up * 2f : aim * 5f + Vector3.up * 2f;
        FoundGun.ServerSpawn(settings, held.gun - 1, ammo, held.size * mySize, net, at.origin, toss, false);
    }

    private void OnServerInput(InputPayload input)
    {
        if (movement.Stopped) return;
        aim = Quaternion.Euler(Mathf.Clamp(input.pitch, -85f, 85f), input.yaw, 0f) * Vector3.forward;
        int active = input.buttons.Has(Buttons.RightHandActive) ? 1 : 0;
        bool down = input.buttons.Has(Buttons.RightClick), edge = down && !before.Has(Buttons.RightClick);
        before = input.buttons;

        for (int hand = 0; hand < 2; hand++)
        {
            if (!Has(hand)) continue;
            bool canThrow = hand == active && movement.CanAct && !disarm.IsTaken(hand) && !health.IsDead;
            if (!canThrow) { pressed[hand] = -1f; continue; }

            if (edge && powers.HoldsFoundGun(hand)) pressed[hand] = powers.ServerJustHeld(hand) ? -1f : 0f;
            else if (down && pressed[hand] >= 0f) pressed[hand] += Time.fixedDeltaTime;
            else if (!down && pressed[hand] >= 0f)
            {
                bool tapped = pressed[hand] < tapTime;
                pressed[hand] = -1f;
                if (tapped) ServerThrowAway(hand);
            }
        }
    }

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned) return;
        for (int hand = 0; hand < 2; hand++)
        {
            if (!Has(hand)) continue;
            if (health.IsDead) { ServerThrowAway(hand); continue; }
            if ((hand == 0 ? net.AmmoLeft.Value : net.AmmoRight.Value) > 0 || disarm.IsTaken(hand)) { emptyFor[hand] = 0f; continue; }
            emptyFor[hand] += Time.fixedDeltaTime;
            if (emptyFor[hand] >= emptyTime) ServerThrowAway(hand);
        }
    }

    // ---------------- Every client ----------------

    private void Update()
    {
        if (!IsSpawned || !body.Applied) return;   // someone who joins later gets the arms first
        for (int hand = 0; hand < 2; hand++)
            if (!shown[hand].Equals(State(hand).Value)) Show(hand);
    }

    // Everything that asks what an arm can do (animations, aiming, the HUD) looks at the loadout, so an arm with just this gun goes in there
    private void Show(int hand)
    {
        Held held = State(hand).Value;
        shown[hand] = held;

        if (ownArm[hand] != null)
        {
            Destroy(Arm(hand));
            SetArm(hand, ownArm[hand]);
            ownArm[hand] = null;
        }
        if (held.gun > 0)
        {
            ownArm[hand] = Arm(hand);
            BodyPart arm = Instantiate(ownArm[hand]);
            arm.powers = new[] { settings.guns[held.gun - 1] };
            SetArm(hand, arm);
        }
        guns.Swap(hand, held.gun > 0 ? held.size : 1f);
        Changed?.Invoke();
    }

    private BodyPart Arm(int hand) => hand == 0 ? loadout.leftArm : loadout.rightArm;

    private void SetArm(int hand, BodyPart arm)
    {
        if (hand == 0) loadout.leftArm = arm;
        else loadout.rightArm = arm;
    }

    // Owner, for the HUD: the gun that a right click would pick up now, or null
    public FoundGun InReach()
    {
        if (health.IsDead || !movement.CanAct) return null;
        Power power = PowerController.PowerAt(Arm(powers.ActiveHand), 1);
        if (power == null || disarm.IsTaken(powers.ActiveHand)) return null;
        foreach (PowerEffect e in power.effects)
            if (e is GunPickUpEffect pickUp)
                return FoundGun.Find(powers.EyePosition, look.Camera.transform.forward, size.Current.Value, pickUp.reach);
        return null;
    }
}
