using UnityEngine;

// On the player. Shows a power's ray on every client when the server says it fired.
public class PowerBeams : MonoBehaviour
{
    [Header("Left, right")]
    [SerializeField] private Transform[] bodyHands;        // what other players see
    [SerializeField] private Transform[] viewmodelHands;   // what the owner sees

    [SerializeField] private Camera playerCamera;
    [SerializeField] private Camera viewmodelCamera;

    private PlayerNetwork net;
    private PlayerLoadout loadout;
    private PlayerGuns guns;
    private readonly PowerBeam[] beams = new PowerBeam[8];   // one per power slot, and then the friendly ones; reused
    private readonly PowerBeam[] prefabs = new PowerBeam[8];
    private readonly bool[] handGone = new bool[2];

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        loadout = GetComponent<PlayerLoadout>();
        guns = GetComponent<PlayerGuns>();
        net.BeamFired += OnBeamFired;
    }

    private void OnDestroy()
    {
        net.BeamFired -= OnBeamFired;
        foreach (var b in beams)
            if (b != null) Destroy(b.gameObject);
    }

    private void OnBeamFired(int slot, Vector3 end, bool friendly)
    {
        int hand = slot / 2;
        Power power = PowerController.PowerAt(hand == 0 ? loadout.leftArm : loadout.rightArm, slot % 2);
        if (power == null || power.beamPrefab == null) return;

        friendly &= power.friendlyBeamPrefab != null;
        PowerBeam prefab = friendly ? power.friendlyBeamPrefab : power.beamPrefab;
        int i = friendly ? slot + 4 : slot, other = friendly ? slot : slot + 4;
        if (beams[other] != null) beams[other].gameObject.SetActive(false);   // the same ray, in another colour
        if (beams[i] == null || prefabs[i] != prefab)
        {
            if (beams[i] != null) Destroy(beams[i].gameObject);
            beams[i] = Instantiate(prefab);
            prefabs[i] = prefab;
        }
        bool fromGun = power.gunPrefab != null && guns.Held(hand) != null;
        beams[i].Fire(() => fromGun && guns.Held(hand) != null ? guns.MuzzlePosition(hand) : HandPosition(hand), end);
    }

    // Owner: while their camera is somewhere else they see their body's arms instead of the first person ones
    private bool viewedFromAway, scoped;
    public bool SeesViewmodel => net.IsOwner && !viewedFromAway;

    public void SetViewedFromAway(bool value)
    {
        viewedFromAway = value;
        viewmodelCamera.enabled = !viewedFromAway && !scoped;
    }

    // Looking through a scope, without the arms in view
    public void SetScoped(bool value)
    {
        scoped = value;
        viewmodelCamera.enabled = !viewedFromAway && !scoped;
    }

    // For a hand that has flown off: the bone shrinks into the wrist, and the palm with it
    public void SetHandGone(int hand, bool gone)
    {
        handGone[hand] = gone;
        ScaleHand(hand, gone ? 0.01f : 1f);
    }

    // The animator puts it back every frame
    private void LateUpdate()
    {
        for (int hand = 0; hand < 2; hand++)
            if (handGone[hand]) ScaleHand(hand, 0.01f);
    }

    // The hands above are spots in the palm, so their parents are the bones
    private void ScaleHand(int hand, float scale) => bodyHands[hand].parent.localScale = viewmodelHands[hand].parent.localScale = Vector3.one * scale;

    // Where something floats in front of this hand. The player themselves sees it higher up, clear of the edge of the screen.
    public Vector3 FloatPosition(int hand) => net.IsOwner
        ? playerCamera.ViewportToWorldPoint(new Vector3(hand == 0 ? 0.27f : 0.73f, 0.33f, 1.1f * transform.lossyScale.x))
        : bodyHands[hand].position + transform.forward * (0.25f * transform.lossyScale.x);

    // Where a ray or rope from this hand should start, as seen on this client
    public Vector3 HandPosition(int hand) => InView((SeesViewmodel ? viewmodelHands : bodyHands)[hand].position);

    // A bit up the forearm from the wrist, so what comes out of it has no gap
    public Vector3 SleevePosition(int hand)
    {
        Transform wrist = (SeesViewmodel ? viewmodelHands : bodyHands)[hand].parent;
        return InView(Vector3.Lerp(wrist.position, wrist.parent.position, 0.4f));
    }

    // Where something on the first person arms appears to be in the world
    public Vector3 InView(Vector3 position)
    {
        if (!SeesViewmodel) return position;

        // The arms have their own camera with its own FOV, so find the spot in the main view that lines up with the hand
        Vector3 onScreen = viewmodelCamera.WorldToViewportPoint(position);
        onScreen.z = Mathf.Max(onScreen.z, playerCamera.nearClipPlane + 0.05f);
        return playerCamera.ViewportToWorldPoint(onScreen);
    }
}
