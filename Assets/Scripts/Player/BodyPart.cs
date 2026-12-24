using UnityEngine;

public enum BodyComponent {Head, Body, LeftArm, RightArm, Legs};

[CreateAssetMenu(menuName = "Game/BodyPart")]
public class BodyPart : ScriptableObject
{
    public ushort id;                 // stable, never reused; this is what goes over the network
    public string displayName;
    public BodyComponent bodyComponent;
    public Sprite icon;
    public GameObject viewPrefab;     // model, muzzle point, sounds; no networking on it
    public Power[] powers;
    [Tooltip("Arms only. Optional thing carried in the hand, like a knife. Not used if a power has a gun.")]
    public HeldItem heldItem;
}