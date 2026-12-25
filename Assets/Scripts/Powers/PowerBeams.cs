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
    private readonly PowerBeam[] beams = new PowerBeam[4];   // one per power slot, reused
    private readonly PowerBeam[] prefabs = new PowerBeam[4];

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        loadout = GetComponent<PlayerLoadout>();
        net.BeamFired += OnBeamFired;
    }

    private void OnDestroy()
    {
        net.BeamFired -= OnBeamFired;
        foreach (var b in beams)
            if (b != null) Destroy(b.gameObject);
    }

    private void OnBeamFired(int slot, Vector3 end)
    {
        int hand = slot / 2;
        Power power = PowerController.PowerAt(hand == 0 ? loadout.leftArm : loadout.rightArm, slot % 2);
        if (power == null || power.beamPrefab == null) return;

        if (beams[slot] == null || prefabs[slot] != power.beamPrefab)
        {
            if (beams[slot] != null) Destroy(beams[slot].gameObject);
            beams[slot] = Instantiate(power.beamPrefab);
            prefabs[slot] = power.beamPrefab;
        }
        beams[slot].Fire(() => HandPosition(hand), end);
    }

    // Where something floats in front of this hand. The player themselves sees it higher up, clear of the edge of the screen.
    public Vector3 FloatPosition(int hand) => net.IsOwner
        ? playerCamera.ViewportToWorldPoint(new Vector3(hand == 0 ? 0.27f : 0.73f, 0.33f, 1.1f * transform.lossyScale.x))
        : bodyHands[hand].position + transform.forward * (0.25f * transform.lossyScale.x);

    // Where a ray or rope from this hand should start, as seen on this client
    public Vector3 HandPosition(int hand)
    {
        if (!net.IsOwner) return bodyHands[hand].position;

        // The arms have their own camera with its own FOV, so find the spot in the main view that lines up with the hand
        Vector3 onScreen = viewmodelCamera.WorldToViewportPoint(viewmodelHands[hand].position);
        onScreen.z = Mathf.Max(onScreen.z, playerCamera.nearClipPlane + 0.05f);
        return playerCamera.ViewportToWorldPoint(onScreen);
    }
}
