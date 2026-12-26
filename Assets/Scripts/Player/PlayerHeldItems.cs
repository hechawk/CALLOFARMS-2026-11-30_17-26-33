using UnityEngine;
using UnityEngine.Rendering;

// Puts the arm's held item in the hand, and takes it away while it's thrown. Runs on every client.
// Uses the same animator states as guns, with the hold clips swapped in by PlayerAnimator.
[DefaultExecutionOrder(105)]   // after PlayerAnimator and PlayerGuns
public class PlayerHeldItems : MonoBehaviour
{
    [SerializeField] private Animator body;
    [SerializeField] private Animator viewmodel;

    [Header("Left, right")]
    [SerializeField] private Transform[] bodyHands;
    [SerializeField] private Transform[] viewmodelHands;

    private static readonly int[] Holding = { Animator.StringToHash("GunL"), Animator.StringToHash("GunR") };
    private static readonly int EmptyState = Animator.StringToHash("Empty");
    private static readonly int DrawState = Animator.StringToHash("GunDraw");

    private PlayerNetwork net;
    private PlayerBody playerBody;
    private PlayerLoadout loadout;
    private PowerController powers;
    private Health health;

    private readonly HeldItem[] bodyItems = new HeldItem[2];
    private readonly HeldItem[] viewmodelItems = new HeldItem[2];
    private readonly float[] returnAt = new float[2];   // 0 = in the hand
    private readonly bool[] wanted = new bool[2];      // would be in the hand if nobody had taken it
    private readonly bool[] taken = new bool[2];
    private bool ready;
    public bool Ready => ready;   // the items are in the hands
    private PlayerAnimator playerAnimator;

    // The item an arm carries, or null. A gun takes its place.
    public static HeldItem ItemOn(BodyPart arm) => arm != null && PowerController.GunIn(arm) == null ? arm.heldItem : null;

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        playerBody = GetComponent<PlayerBody>();
        loadout = GetComponent<PlayerLoadout>();
        powers = GetComponent<PowerController>();
        health = GetComponent<Health>();
        playerAnimator = GetComponent<PlayerAnimator>();
        net.ClientEventReceived += OnPlayerEvent;
    }

    private void OnDestroy() => net.ClientEventReceived -= OnPlayerEvent;

    private void Update()
    {
        if (!net.IsSpawned) return;
        if (!ready && playerBody.Applied) Equip();

        for (int hand = 0; hand < 2; hand++)
            if (returnAt[hand] > 0f && Time.time >= returnAt[hand] && !health.IsDead) SetHeld(hand, true);
    }

    private void Equip()
    {
        ready = true;
        for (int hand = 0; hand < 2; hand++)
        {
            HeldItem prefab = ItemOn(ArmPart(hand));
            if (prefab == null) continue;

            bodyItems[hand] = Spawn(prefab, bodyHands[hand], hand);
            if (net.IsOwner)
            {
                // Same rules as the arms: your own body only casts a shadow, the first person copy is only drawn by its camera
                foreach (var r in bodyItems[hand].GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = ShadowCastingMode.ShadowsOnly;

                viewmodelItems[hand] = Spawn(prefab, viewmodelHands[hand], hand);
                foreach (var r in viewmodelItems[hand].GetComponentsInChildren<Renderer>(true))
                {
                    r.gameObject.layer = viewmodel.gameObject.layer;
                    r.shadowCastingMode = ShadowCastingMode.Off;
                }
            }
            SetHeld(hand, true);
        }
    }

    private HeldItem Spawn(HeldItem prefab, Transform handBone, int hand)
    {
        HeldItem item = Instantiate(prefab);
        item.AttachTo(handBone, hand, transform.lossyScale.x);
        return item;
    }

    private void OnPlayerEvent(PlayerEvent e, Vector3 data)
    {
        if (e != PlayerEvent.ShotFired) return;
        int slot = Mathf.RoundToInt(data.x), hand = slot / 2;
        Power power = PowerController.PowerAt(ArmPart(hand), slot % 2);
        if (bodyItems[hand] == null || power == null || !power.itemLeavesHand) return;

        SetHeld(hand, false);
        returnAt[hand] = Time.time + Mathf.Max(0.1f, powers.CooldownFor(power.cooldown));
    }

    // For something that is out for as long as it takes, like a grappling hook. Runs on every client.
    // False if the items aren't in the hands yet, so try again later.
    public bool SetAway(int hand, bool away)
    {
        if (!ready || bodyItems[hand] == null) return false;
        SetHeld(hand, !away);
        playerAnimator.SetItemAway(hand, away);
        return true;
    }

    // The item in this hand right now, as others see it, or null
    public Transform InHand(int hand) => ready && bodyItems[hand] != null && bodyItems[hand].gameObject.activeSelf && !bodyItems[hand].IsEmpty ? bodyItems[hand].transform : null;

    // Null while it's not in the hand
    public HeldItem Item(int hand, bool firstPerson)
    {
        HeldItem item = (firstPerson ? viewmodelItems : bodyItems)[hand];
        return item != null && item.gameObject.activeSelf ? item : null;
    }

    public Transform HandBone(int hand, bool firstPerson) => (firstPerson ? viewmodelHands : bodyHands)[hand];

    // Pulled out of the hand by a magnet. Whatever else happens to it, it stays gone until this is off again.
    public void SetTaken(int hand, bool value)
    {
        if (taken[hand] == value) return;
        taken[hand] = value;
        if (ready && bodyItems[hand] != null) Refresh(hand);
    }

    // Plays taking the item out again, if it's in the hand
    public void Redraw(int hand)
    {
        if (!ready || bodyItems[hand] == null || !bodyItems[hand].gameObject.activeSelf) return;
        body.CrossFadeInFixedTime(DrawState, 0.05f, 1 + hand, 0f);
        if (net.IsOwner) viewmodel.CrossFadeInFixedTime(DrawState, 0.05f, 1 + hand, 0f);
    }

    // Changes one of the item's materials, e.g. for its colour
    public void SetMaterial(int hand, int index, Material material)
    {
        Swap(bodyItems[hand]);
        Swap(viewmodelItems[hand]);

        void Swap(HeldItem item)
        {
            if (item == null) return;
            foreach (Renderer r in item.GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = r.sharedMaterials;
                if (index >= materials.Length) continue;
                materials[index] = material;
                r.sharedMaterials = materials;
            }
        }
    }

    // 1 = normal. False if the items aren't in the hands yet, so try again later.
    public bool SetSize(int hand, float size)
    {
        if (!ready || bodyItems[hand] == null) return false;
        bodyItems[hand].SetSize(size, false);
        if (viewmodelItems[hand] != null) viewmodelItems[hand].SetSize(size, true);
        return true;
    }

    // How far the first person arm moves out of the way for the item it's holding
    public Vector3 FirstPersonOffset(int hand)
    {
        HeldItem item = viewmodelItems[hand];
        return item != null && item.gameObject.activeSelf ? item.FirstPersonArmOffset : Vector3.zero;
    }

    private void SetHeld(int hand, bool held)
    {
        returnAt[hand] = 0f;
        wanted[hand] = held;
        Refresh(hand);
    }

    private void Refresh(int hand)
    {
        bool held = wanted[hand] && !taken[hand];
        bodyItems[hand].Show(held);
        if (viewmodelItems[hand] != null) viewmodelItems[hand].Show(held);

        SetHeld(body, hand, held);
        if (net.IsOwner) SetHeld(viewmodel, hand, held);
    }

    private static void SetHeld(Animator animator, int hand, bool held)
    {
        int layer = 1 + hand;   // layer 1 = left arm, 2 = right arm
        animator.SetBool(Holding[hand], held);

        // Take out the new one, unless the hand is busy with another power
        if (held && !animator.IsInTransition(layer) && animator.GetCurrentAnimatorStateInfo(layer).shortNameHash == EmptyState)
            animator.CrossFadeInFixedTime(DrawState, 0.05f, layer, 0f);
    }

    private BodyPart ArmPart(int hand) => hand == 0 ? loadout.leftArm : loadout.rightArm;
}
