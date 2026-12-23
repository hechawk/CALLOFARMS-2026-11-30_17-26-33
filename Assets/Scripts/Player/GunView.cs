using UnityEngine;

// On a gun prefab. Cosmetic only: plays the gun's own moving parts (slide, trigger, magazine) and the muzzle flash.
public class GunView : MonoBehaviour
{
    [SerializeField] private Animator animator;
    [SerializeField] private Transform muzzle;
    [SerializeField] private GameObject flash;          // optional, shown for a moment on every shot
    [SerializeField] private float flashTime = 0.04f;

    [Header("Animations")]
    [Tooltip("How the arms hold and use this gun. Empty = like the pistol.")]
    [SerializeField] private GunAnimations animations;
    [Tooltip("Length in seconds of the reload clip on this gun's own animator (slide, magazine)")]
    [SerializeField, Min(0.05f)] private float reloadClipLength = 1.5f;

    [Header("Where the gun sits in the hand (metres, in the hand bone's own axes)")]
    [SerializeField] private Vector3 grip = new Vector3(0f, 0.105f, 0.06f);

    private static readonly int FireState = Animator.StringToHash("Fire");
    private static readonly int EmptyState = Animator.StringToHash("Empty");
    private static readonly int ReloadState = Animator.StringToHash("Reload");
    private static readonly int IdleState = Animator.StringToHash("Idle");
    private static readonly int ReloadSpeed = Animator.StringToHash("ReloadSpeed");

    private float flashUntil;
    private int flashFrame;

    public Transform Muzzle => muzzle;
    public GunAnimations Animations => animations;

    // hand: 0 = left, 1 = right. playerScale: the player's current size, so the gun grows and shrinks with them.
    public void AttachTo(Transform handBone, int hand, float playerScale)
    {
        transform.SetParent(handBone, false);
        float boneScale = handBone.lossyScale.x / playerScale;   // the skeleton was imported at 100x
        transform.localScale = Vector3.one / boneScale;
        transform.localPosition = grip / boneScale;
        transform.localRotation = Quaternion.Euler(-90f, hand == 0 ? -90f : 90f, 0f);
    }

    public void Fire()
    {
        Play(FireState);
        if (flash == null) return;
        flash.transform.localRotation = Quaternion.AngleAxis(Random.Range(0f, 360f), Vector3.up);   // Y points out of the barrel
        flash.SetActive(true);
        flashUntil = Time.time + flashTime;
        flashFrame = Time.frameCount;
    }

    // The owner's third person copy is invisible, so its flash should be too
    public void HideFlash()
    {
        if (flash != null) flash.SetActive(false);
        flash = null;
    }

    public void DryFire() => Play(EmptyState);

    public void Reload(float seconds)
    {
        if (!isActiveAndEnabled) return;
        animator.SetFloat(ReloadSpeed, reloadClipLength / seconds);
        Play(ReloadState);
    }

    public void Show(bool visible)
    {
        if (gameObject.activeSelf == visible) return;
        gameObject.SetActive(visible);
        if (visible) Play(IdleState);
        else if (flash != null) flash.SetActive(false);
    }

    private void Play(int state)
    {
        if (isActiveAndEnabled) animator.Play(state, 0, 0f);
    }

    private void Update()
    {
        // Always drawn for at least one frame, because shots can arrive in FixedUpdate, where the clock is behind
        if (flash != null && flash.activeSelf && Time.frameCount > flashFrame && Time.time >= flashUntil) flash.SetActive(false);
    }
}
