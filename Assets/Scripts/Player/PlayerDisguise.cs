using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;

// Looking like an object or another player. The server decides; every client hides the real body and shows a copy of the other thing.
// The real body and everything it holds carries on underneath, so changing back is only showing it again.
[DefaultExecutionOrder(900)]   // after the camera effects, before the death camera
public class PlayerDisguise : NetworkBehaviour
{
    private enum Kind : byte { None, Object, Player }

    private struct State : INetworkSerializable, IEquatable<State>
    {
        public Kind kind;
        public NetworkObjectReference source;   // what to copy
        public bool isProp;                     // copy one of our own props instead
        public byte prop;
        public ulong copied;                    // whose player it is
        public float scale;                     // how much bigger the copy is than the player
        public float height, radius;            // of the player while they look like this, at their normal size

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref kind);
            if (kind == Kind.None) return;
            s.SerializeValue(ref source);
            s.SerializeValue(ref isProp);
            s.SerializeValue(ref prop);
            s.SerializeValue(ref copied);
            s.SerializeValue(ref scale);
            s.SerializeValue(ref height);
            s.SerializeValue(ref radius);
        }

        public bool Equals(State o) => kind == o.kind && source.Equals(o.source) && isProp == o.isProp && prop == o.prop && copied == o.copied
            && scale == o.scale && height == o.height && radius == o.radius;
    }

    [Tooltip("What they turn into when they aren't aiming at an object")]
    [SerializeField] private GameObject[] props;
    [SerializeField] private ParticleSystem puff;
    [SerializeField] private Transform body;
    [SerializeField] private Animator bodyAnimator;

    [Header("Camera, as an object")]
    [SerializeField] private Camera cam;
    [SerializeField] private float cameraDistance = 3f;
    [SerializeField] private float cameraTime = 0.2f;
    [SerializeField] private float minPitch = -10f, maxPitch = 80f;

    private const float Moving = 0.3f;   // metres per second
    private const float TurnSpeed = 360f;
    private static readonly int[] Holding = { Animator.StringToHash("GunL"), Animator.StringToHash("GunR") };
    private static readonly int HoldState = Animator.StringToHash("GunMove");

    private readonly NetworkVariable<State> state = new();
    private readonly NetworkVariable<float> facing = new();   // objects only turn while they move

    private PlayerNetwork net;
    private PlayerLook look;
    private Movement movement;
    private Health health;
    private PowerController powers;
    private PowerBeams beams;
    private PlayerAnimator playerAnimator;
    private ModularCharacter character;
    private SizeModifiable size;

    public bool IsOn => state.Value.kind != Kind.None;
    public bool IsObject => state.Value.kind == Kind.Object;
    public ulong CopiedPlayer => state.Value.copied;
    public bool IsPlayer => state.Value.kind == Kind.Player;

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        look = GetComponent<PlayerLook>();
        movement = GetComponent<Movement>();
        health = GetComponent<Health>();
        powers = GetComponent<PowerController>();
        beams = GetComponent<PowerBeams>();
        playerAnimator = GetComponent<PlayerAnimator>();
        character = GetComponent<ModularCharacter>();
        size = GetComponent<SizeModifiable>();
        health.ServerDamaged += OnServerDamaged;
    }

    public override void OnDestroy()
    {
        health.ServerDamaged -= OnServerDamaged;
        base.OnDestroy();
    }

    public override void OnNetworkSpawn() => state.OnValueChanged += OnStateChanged;

    public override void OnNetworkDespawn()
    {
        state.OnValueChanged -= OnStateChanged;
        if (copy != null) Destroy(copy.gameObject);
    }

    // Turrets and creatures fall for it: they leave objects alone, and whoever looks like their owner. They don't see anyone hidden in smoke either.
    public static bool Fools(Movement player, PlayerNetwork creatureOwner) =>
        PlayerSmoke.Hides(player) || player.TryGetComponent(out PlayerDisguise disguise) &&
        (disguise.IsObject || (disguise.IsPlayer && creatureOwner != null && disguise.CopiedPlayer == creatureOwner.OwnerClientId));

    // ---------------- Server ----------------

    public int ServerSlot { get; private set; }
    private DisguiseEffect settings;
    private Vector3 changedAt;

    // target: null = one of the props
    public void ServerStart(DisguiseEffect effect, int slot, NetworkObject target)
    {
        settings = effect;
        ServerSlot = slot;
        changedAt = transform.position;

        float own = size.Current.Value;
        var next = new State { kind = effect.asPlayer ? Kind.Player : Kind.Object, isProp = target == null };
        if (target != null) next.source = target;
        else next.prop = (byte)UnityEngine.Random.Range(0, props.Length);

        // The body also gets as small as what it copies. When that's bigger, ServerAddSolids makes them easier to hit.
        if (effect.asPlayer)
        {
            next.copied = target.OwnerClientId;
            next.scale = target.GetComponent<SizeModifiable>().Current.Value / own;
            next.radius = movement.FullRadius * Mathf.Min(1f, next.scale);
            next.height = movement.FullHeight * Mathf.Min(1f, next.scale);
        }
        else
        {
            Transform source = target != null ? target.transform : props[next.prop].transform;
            Vector3 space = SizeOf(source) / own;
            next.scale = 1f / own;
            next.radius = Mathf.Clamp(Mathf.Min(space.x, space.z) / 2f, 0.2f, movement.FullRadius);
            next.height = Mathf.Clamp(space.y, next.radius * 2f, movement.FullHeight);
            facing.Value = target != null ? source.eulerAngles.y : transform.eulerAngles.y;
        }
        state.Value = next;
    }

    // Does nothing if they aren't disguised
    public void ServerReveal()
    {
        if (!IsServer || !IsOn) return;
        bool wasObject = IsObject;
        state.Value = default;
        if (wasObject) movement.ServerSetSlowed(1f);
        powers.ServerStartCooldown(ServerSlot);
        if (!health.IsDead) movement.ServerMakeRoom(changedAt);
    }

    private void OnServerDamaged(DamageInfo info, bool lethal) => ServerReveal();

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned || !IsOn) return;
        if (health.IsDead || !movement.CanAct || movement.Pulled) { ServerReveal(); return; }
        if (!IsObject || movement.Stopped) return;

        movement.ServerSetSlowed(settings.moveSpeed);
        if (movement.HorizontalVelocity.magnitude > Moving)
            facing.Value = Mathf.MoveTowardsAngle(facing.Value, transform.eulerAngles.y, TurnSpeed * Time.fixedDeltaTime);
    }

    // ---------------- Every client ----------------

    private Transform copy;
    private float copyHeight, copyWidth;
    private readonly List<Renderer> hidden = new();
    private float pulledBack;   // camera: 0 = first person, 1 = behind the object

    private void OnStateChanged(State previous, State current)
    {
        if (previous.kind != Kind.None) Remove();
        if (current.kind != Kind.None) Show(current);

        ParticleSystem smoke = Instantiate(puff, transform.position, Quaternion.identity);
        smoke.transform.localScale = Vector3.one * transform.lossyScale.x;
    }

    private void Show(State now)
    {
        if (IsServer || IsOwner) movement.SetShape(now.height, now.radius, now.kind == Kind.Player);

        copy = new GameObject("Disguise").transform;
        copy.SetParent(transform, false);
        copy.localPosition = Vector3.down * movement.FeetBelow;
        copy.localScale = Vector3.one * now.scale;

        HideBody();
        NetworkObject source = null;
        bool found = !now.isProp && now.source.TryGet(out source);
        if (now.kind == Kind.Player)
        {
            if (found) playerAnimator.Double = CopyLook(source.GetComponent<PlayerDisguise>(), copy, IsOwner);   // walks like us, holding what they hold
            if (IsServer && now.scale > 1.01f) AddBiggerBody();
            return;
        }

        // Gone already? Then a prop is better than nothing
        CopyObject(found ? source.transform : props[now.prop].transform, copy, IsServer ? gameObject.layer : -1, out Bounds space);
        copyHeight = space.size.y;
        copyWidth = Mathf.Max(space.size.x, space.size.z);
        Place();
        if (IsOwner) beams.SetViewedFromAway(true);
    }

    private void Remove()
    {
        if (copy != null)
        {
            copy.gameObject.SetActive(false);   // Destroy waits until the end of the frame, and it would be in the way of their first shot
            Destroy(copy.gameObject);
        }
        copy = null;
        playerAnimator.Double = null;
        foreach (Renderer r in hidden)
            if (r != null) r.enabled = true;
        hidden.Clear();
        if (IsServer || IsOwner) movement.SetShape(movement.FullHeight, movement.FullRadius, true);

        // Straight back to first person, to see who did it
        if (!IsOwner) return;
        beams.SetViewedFromAway(false);
        if (pulledBack <= 0f) return;
        pulledBack = 0f;
        cam.transform.localPosition = Vector3.zero;
        cam.transform.localRotation = Quaternion.identity;
    }

    // With the renderers' own switches, because going underground and turning into a missile use the other one
    private void HideBody()
    {
        Hide(body.gameObject);
        foreach (GameObject part in character.Parts) Hide(part);

        void Hide(GameObject thing)
        {
            foreach (Renderer r in thing.GetComponentsInChildren<Renderer>(true))
            {
                if (!r.enabled) continue;
                r.enabled = false;
                hidden.Add(r);
            }
        }
    }

    // ---------------- Copying ----------------

    // In metres, seen from its own direction
    public static Vector3 SizeOf(Transform source)
    {
        Bounds space = default;
        bool first = true;
        Matrix4x4 toSource = Upright(source).inverse;
        foreach (Renderer r in Parts(source)) Measure(r, toSource * r.transform.localToWorldMatrix, ref space, ref first);
        return space.size;
    }

    private static Matrix4x4 Upright(Transform source) => Matrix4x4.TRS(source.position, Quaternion.Euler(0f, source.eulerAngles.y, 0f), Vector3.one);

    private static IEnumerable<Renderer> Parts(Transform source)
    {
        foreach (Renderer r in source.GetComponentsInChildren<Renderer>())
            if (r.enabled && MeshOf(r) != null) yield return r;
    }

    private static Mesh MeshOf(Renderer r) =>
        r is SkinnedMeshRenderer skinned ? skinned.sharedMesh : r is MeshRenderer && r.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;

    private static void Measure(Renderer r, Matrix4x4 place, ref Bounds space, ref bool first)
    {
        Bounds b = MeshOf(r).bounds;
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = place.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1)));
            if (first) space = new Bounds(corner, Vector3.zero);
            else space.Encapsulate(corner);
            first = false;
        }
    }

    // Only what it looks like: no scripts. It stands in the middle of its new parent.
    // solidLayer: -1 = can't be hit
    private static void CopyObject(Transform source, Transform parent, int solidLayer, out Bounds space)
    {
        space = default;
        bool first = true;
        Matrix4x4 toSource = Upright(source).inverse;
        foreach (Renderer r in Parts(source)) Measure(r, toSource * r.transform.localToWorldMatrix, ref space, ref first);
        var middle = new Vector3(space.center.x, space.min.y, space.center.z);

        foreach (Renderer r in Parts(source))
        {
            var part = new GameObject(r.name, typeof(MeshFilter), typeof(MeshRenderer));
            part.transform.SetParent(parent, false);
            part.transform.localPosition = toSource.MultiplyPoint3x4(r.transform.position) - middle;
            part.transform.localRotation = toSource.rotation * r.transform.rotation;
            part.transform.localScale = r.transform.lossyScale;
            part.GetComponent<MeshFilter>().sharedMesh = MeshOf(r);
            var renderer = part.GetComponent<MeshRenderer>();
            renderer.sharedMaterials = r.sharedMaterials;
            var colours = new MaterialPropertyBlock();
            r.GetPropertyBlock(colours);
            renderer.SetPropertyBlock(colours);
            if (solidLayer < 0) continue;

            // Shots hit all of it, but nobody bumps into it
            part.layer = solidLayer;
            part.AddComponent<BoxCollider>().excludeLayers = ~0;
        }
    }

    private void AddBiggerBody()
    {
        var solid = new GameObject("Body") { layer = gameObject.layer }.AddComponent<CapsuleCollider>();
        solid.transform.SetParent(copy, false);
        solid.center = Vector3.up * movement.FeetBelow;
        solid.height = movement.FullHeight;
        solid.radius = movement.FullRadius;
        solid.excludeLayers = ~0;
    }

    // Their skeleton with what's in its hands, and then their parts on it. It stands on its parent's pivot. Also used for clones.
    // hidden: only a shadow
    public static Animator CopyLook(PlayerDisguise other, Transform copy, bool hidden)
    {
        Transform skeleton = Instantiate(other.body.gameObject, copy).transform;
        skeleton.localPosition = Vector3.zero;
        skeleton.localRotation = other.body.localRotation;
        var bones = new Dictionary<string, Transform>();
        foreach (Transform bone in skeleton.GetComponentsInChildren<Transform>(true)) bones[bone.name] = bone;

        foreach (GameObject part in other.character.Parts)
            foreach (SkinnedMeshRenderer r in part.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var skin = new GameObject(r.name).AddComponent<SkinnedMeshRenderer>();
                skin.transform.SetParent(copy, false);
                skin.sharedMesh = r.sharedMesh;
                skin.sharedMaterials = r.sharedMaterials;
                skin.bones = Array.ConvertAll(r.bones, b => b != null && bones.TryGetValue(b.name, out Transform bone) ? bone : null);
                skin.rootBone = r.rootBone != null && bones.TryGetValue(r.rootBone.name, out Transform root) ? root : skeleton;
                skin.localBounds = r.localBounds;
            }

        Animator animator = Find(skeleton, other.body, other.bodyAnimator.transform).GetComponent<Animator>();
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        foreach (HeldItem item in skeleton.GetComponentsInChildren<HeldItem>(true)) Hold(item.transform);
        foreach (GunView gun in skeleton.GetComponentsInChildren<GunView>(true)) Hold(gun.transform);

        foreach (Renderer r in copy.GetComponentsInChildren<Renderer>(true))
        {
            r.enabled = true;
            r.forceRenderingOff = false;
            r.shadowCastingMode = hidden ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On;   // it would block our own view
        }
        return animator;

        void Hold(Transform item)
        {
            item.gameObject.SetActive(true);
            int hand = 1;
            for (Transform t = item; t != skeleton; t = t.parent)
                if (t.name.EndsWith("LeftHand")) hand = 0;
            animator.SetBool(Holding[hand], true);
            animator.Play(HoldState, 1 + hand);
        }
    }

    // The same child in a copy
    private static Transform Find(Transform copied, Transform original, Transform child)
    {
        if (child == original) return copied;
        return Find(copied, original, child.parent).GetChild(child.GetSiblingIndex());
    }

    // ---------------- Every frame ----------------

    private void LateUpdate()
    {
        if (!IsSpawned || !IsObject || copy == null) return;
        Place();
        if (IsOwner) MoveCamera();
    }

    private void Place()
    {
        copy.rotation = Quaternion.Euler(0f, facing.Value, 0f);

        // Exactly on the ground: a gap, or being a bit in the floor, would give them away
        float grown = transform.lossyScale.y, feet = movement.FeetBelow * grown, margin = 0.12f * grown;
        bool standing = Physics.Raycast(transform.position, Vector3.down, out RaycastHit ground, feet + margin, Scenery, QueryTriggerInteraction.Ignore) && ground.distance > feet - margin;
        copy.position = transform.position + Vector3.down * (standing ? ground.distance : feet);
    }

    private int Scenery => ~((1 << gameObject.layer) | (1 << 2));

    private void MoveCamera()
    {
        pulledBack = Mathf.MoveTowards(pulledBack, 1f, Time.deltaTime / Mathf.Max(0.01f, cameraTime));
        float grown = copy.lossyScale.x;
        Quaternion rotation = Quaternion.Euler(Mathf.Clamp(look.Pitch + 12f, minPitch, maxPitch), look.Yaw, 0f);
        Vector3 focus = copy.position + Vector3.up * (copyHeight * 0.7f * grown + 0.4f);
        float distance = cameraDistance + Mathf.Max(copyHeight, copyWidth) * 0.9f * grown;
        PlayerBurrow.PlaceCamera(cam.transform, cam.transform.parent, focus, rotation, PlayerBurrow.ClearDistance(focus, rotation, distance, Scenery), pulledBack);
    }
}
