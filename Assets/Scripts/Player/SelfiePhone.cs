using System.Collections;
using UnityEngine;

// On the selfie stick. Shows the player what the photo will catch while they hold the button,
// freezes the picture when it's taken, and flashes for everyone. Cosmetic only.
public class SelfiePhone : MonoBehaviour
{
    [SerializeField] private Power selfie;
    [SerializeField] private PhotoTargetEffect photo;
    [SerializeField] private Renderer screen;
    [SerializeField] private Light flash;
    [SerializeField] private int pictureHeight = 256;
    [SerializeField] private float flashTime = 0.12f;
    [Tooltip("Seconds the taken photo stays on the screen")]
    [SerializeField] private float showPhotoTime = 0.8f;

    private PlayerNetwork net;
    private PlayerLoadout loadout;
    private Camera eye;         // only set on the owner's first person copy
    private Camera lens;
    private RenderTexture picture;

    // Not Awake: the item is put in the hand after it's created
    private void Start()
    {
        flash.enabled = false;
        screen.enabled = false;
        net = GetComponentInParent<PlayerNetwork>();
        if (net == null) return;
        loadout = net.GetComponent<PlayerLoadout>();
        net.ClientEventReceived += OnPlayerEvent;

        if (net.IsOwner && GetComponentInParent<ViewmodelArmOffset>() != null) SetUpScreen();
    }

    private void OnDestroy()
    {
        if (net != null) net.ClientEventReceived -= OnPlayerEvent;
        if (lens != null) Destroy(lens.gameObject);
        if (picture != null) { picture.Release(); Destroy(picture); }
    }

    private void SetUpScreen()
    {
        eye = net.GetComponent<PlayerLook>().Camera;
        picture = new RenderTexture(Mathf.RoundToInt(pictureHeight * photo.aspect), pictureHeight, 24);

        lens = new GameObject("Selfie Camera").AddComponent<Camera>();
        lens.enabled = false;
        lens.targetTexture = picture;
        lens.cullingMask = eye.cullingMask;
        lens.fieldOfView = photo.verticalFov;
        lens.aspect = photo.aspect;
        lens.nearClipPlane = 0.1f;
        lens.farClipPlane = eye.farClipPlane;

        // Flipped like a mirror, so someone behind on the right is on the right of the screen
        Material material = screen.material;
        material.mainTexture = picture;
        material.mainTextureScale = new Vector2(-1f, 1f);
        material.mainTextureOffset = new Vector2(1f, 0f);
    }

    private void LateUpdate()
    {
        if (lens == null || !lens.enabled) return;
        photo.GetCamera(eye.transform.position, eye.transform.forward, out Vector3 position, out Quaternion rotation);
        lens.transform.SetPositionAndRotation(position, rotation);
    }

    private void OnPlayerEvent(PlayerEvent e, Vector3 data)
    {
        if (e == PlayerEvent.ChargeCancelled) { if (IsSelfie(data)) ShowLive(false); }
        else if (e == PlayerEvent.ChargeStarted) { if (IsSelfie(data)) { StopAllCoroutines(); flash.enabled = false; ShowLive(true); } }
        else if (e == PlayerEvent.ShotFired && IsSelfie(data) && isActiveAndEnabled) StartCoroutine(TakePhoto());
    }

    private bool IsSelfie(Vector3 data)
    {
        int slot = Mathf.RoundToInt(data.x);
        return PowerController.PowerAt(slot < 2 ? loadout.leftArm : loadout.rightArm, slot % 2) == selfie;
    }

    private void ShowLive(bool on)
    {
        if (lens == null) return;
        lens.enabled = on;
        screen.enabled = on;
    }

    private IEnumerator TakePhoto()
    {
        if (lens != null) lens.enabled = false;   // the last picture stays on the screen
        flash.enabled = true;
        yield return new WaitForSeconds(flashTime);
        flash.enabled = false;
        yield return new WaitForSeconds(showPhotoTime);
        screen.enabled = false;
    }
}
