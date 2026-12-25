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
    public Power[] powers;
    [Tooltip("Arms only. Optional thing carried in the hand, like a knife. Not used if a power has a gun.")]
    public HeldItem heldItem;

    public bool IsArm => bodyComponent is BodyComponent.LeftArm or BodyComponent.RightArm;

    // Which slots it can go in
    public bool Fits(BodyComponent slot) =>
        bodyComponent == slot || (IsArm && slot is (BodyComponent.LeftArm or BodyComponent.RightArm));

    public GameObject ViewFor(BodyComponent slot) => slot == bodyComponent ? viewPrefab : otherSidePrefab;
}