using UnityEngine;

public enum BodyComponent {Head, Body, LeftArm, RightArm, Legs};

[CreateAssetMenu(menuName = "Game/BodyPart")]
public class BodyPart : ScriptableObject
{
    public ushort id;                 // stable, never reused; this is what goes over the network
    public string displayName;
    [Tooltip("Arms can be worn on either side. For them this is only which side View Prefab is made for.")]
    public BodyComponent bodyComponent;
    public Sprite icon;
    public GameObject viewPrefab;     // model, muzzle point, sounds; no networking on it
    [Tooltip("Arms only. The same model for the other side.")]
    public GameObject otherSidePrefab;
    [Tooltip("Two for each arm: left click and right click. A two-handed arm has four: Q, E, left click and right click.")]
    public Power[] powers;
    [Tooltip("Arms only. Takes up both sides. The left arm gets the first two powers, the right arm the other two and the held item.")]
    public bool twoHanded;
    [Header("Passive, for as long as it's worn. 1 = normal")]
    [Min(0.1f)] public float moveSpeed = 1f;
    [Min(0.1f)] public float jumpHeight = 1f;
    [Header("Held")]
    [Tooltip("Arms only. Optional thing carried in the hand, like a knife. Not used if a power has a gun.")]
    public HeldItem heldItem;
    [Tooltip("Two-handed arms only. What the left hand carries.")]
    public HeldItem leftHeldItem;

    // In a match every arm has two powers, so a two-handed one is split up
    public BodyPart Half(bool right)
    {
        BodyPart half = Instantiate(this);
        half.powers = new[] { PowerController.PowerAt(this, right ? 2 : 0), PowerController.PowerAt(this, right ? 3 : 1) };
        if (!right) half.heldItem = leftHeldItem;
        return half;
    }

    public bool IsArm => bodyComponent is BodyComponent.LeftArm or BodyComponent.RightArm;

    // Which slots it can go in
    public bool Fits(BodyComponent slot) =>
        bodyComponent == slot || (IsArm && slot is (BodyComponent.LeftArm or BodyComponent.RightArm));

    public GameObject ViewFor(BodyComponent slot) => slot == bodyComponent ? viewPrefab : otherSidePrefab;
}