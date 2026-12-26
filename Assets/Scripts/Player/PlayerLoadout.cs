using UnityEngine;

public class PlayerLoadout : MonoBehaviour
{
    public BodyPart leftArm;
    public BodyPart rightArm;
    public BodyPart head;
    public BodyPart body;
    public BodyPart legs;

    [Tooltip("On for the lobby Player. Off for the in-game player prefab, which is built from the network.")]
    [SerializeField] private bool buildFromFieldsOnStart = true;

    private ModularCharacter character;
    private bool built;

    private void Awake()
    {
        character = GetComponent<ModularCharacter>();
    }

    private void Start()
    {
        if (buildFromFieldsOnStart) Build();
    }

    public void Build()
    {
        if (built) return;
        built = true;

        character.SetPart(head, BodyComponent.Head);
        character.SetPart(leftArm, BodyComponent.LeftArm);
        character.SetPart(rightArm, BodyComponent.RightArm);
        character.SetPart(body, BodyComponent.Body);
        character.SetPart(legs, BodyComponent.Legs);
    }

    // Sets which parts are chosen, without building anything
    public void SetParts(Loadout l, BodyPartLibrary library)
    {
        head = library.Get(l.head);
        body = library.Get(l.body);
        leftArm = library.Get(l.leftArm);
        rightArm = library.Get(l.rightArm);
        legs = library.Get(l.legs);

        if (buildFromFieldsOnStart) return;   // the lobby keeps the real parts
        if (TwoHanded)
        {
            BodyPart both = leftArm;
            leftArm = both.Half(false);
            rightArm = both.Half(true);
        }
        SetPassives();
    }

    public bool TwoHanded => leftArm != null && leftArm.twoHanded;

    private void SetPassives()
    {
        if (!TryGetComponent(out Movement movement)) return;
        float speed = 1f, jump = 1f;
        foreach (BodyPart part in new[] { head, body, leftArm, TwoHanded ? null : rightArm, legs })
        {
            if (part == null) continue;
            speed *= part.moveSpeed;
            jump *= part.jumpHeight;
        }
        movement.SetPassive(speed, jump);
    }

    public void Apply(Loadout l, BodyPartLibrary library)
    {
        SetParts(l, library);
        Build();
    }

    // Lobby: turn the current selection into something we can send
    public Loadout ToLoadout(BodyPartLibrary library) => new Loadout
    {
        isSet = true,
        head = library.IndexOf(head),
        body = library.IndexOf(body),
        leftArm = library.IndexOf(leftArm),
        rightArm = library.IndexOf(rightArm),
        legs = library.IndexOf(legs),
    };
}