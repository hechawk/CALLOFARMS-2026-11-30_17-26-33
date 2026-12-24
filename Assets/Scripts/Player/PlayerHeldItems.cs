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
    private Health health;

    private readonly HeldItem[] bodyItems = new HeldItem[2];
    private readonly HeldItem[] viewmodelItems = new HeldItem[2];
    private readonly float[] returnAt = new float[2];   // 0 = in the hand
    private bool ready;
    private PlayerAnimator playerAnimator;

    // The item an arm carries, or null. A gun takes its place.
    public static HeldItem ItemOn(BodyPart arm) => arm != null && PowerController.GunIn(arm) == null ? arm.heldItem : null;

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        playerBody = GetComponent<PlayerBody>();
        loadout = GetComponent<PlayerLoadout>();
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
        returnAt[hand] = Time.time + Mathf.Max(0.1f, power.cooldown);
    }

    // For something that is out for as long as it takes, like a grappling hook. Runs on every client.
    public void SetAway(int hand, bool away)
    {
        if (!ready || bodyItems[hand] == null) return;
        SetHeld(hand, !away);
        playerAnimator.SetItemAway(hand, away);
    }

    private void SetHeld(int hand, bool held)
    {
        returnAt[hand] = 0f;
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
