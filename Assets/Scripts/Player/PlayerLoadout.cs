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
        if (built) return; // AttachPart can't undo itself, so never build twice
        built = true;

        Attach(head);
        Attach(leftArm);
        Attach(rightArm);
        Attach(body);
        Attach(legs);
    }

    private void Attach(BodyPart part)
    {
        if (part != null) character.AttachPart(part.viewPrefab);
    }

    // Sets which parts are chosen, without building anything
    public void SetParts(Loadout l, BodyPartLibrary library)
    {
        head = library.Get(l.head);
        body = library.Get(l.body);
        leftArm = library.Get(l.leftArm);
        rightArm = library.Get(l.rightArm);
        legs = library.Get(l.legs);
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