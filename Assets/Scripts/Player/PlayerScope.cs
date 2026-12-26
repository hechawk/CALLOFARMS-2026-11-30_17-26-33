using UnityEngine;

// Looking through a scope, on a gun or in the hand: the arms and gun disappear, and the HUD shows the inside of the scope. The zoom is in CameraEffects.
// Only does something for the player's own screen.
public class PlayerScope : MonoBehaviour
{
    [Tooltip("Seconds until the gun is up at the eye")]
    [SerializeField] private float raiseTime = 0.15f;

    private PlayerNetwork net;
    private PowerController powers;
    private PlayerGuns guns;
    private PowerBeams beams;
    private PlayerSpotter spotter;
    private float raised;

    public bool IsOn { get; private set; }
    public float Fov { get; private set; }   // 0 = no scope is being used

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        powers = GetComponent<PowerController>();
        guns = GetComponent<PlayerGuns>();
        beams = GetComponent<PowerBeams>();
        spotter = GetComponent<PlayerSpotter>();
    }

    private void Update()
    {
        if (!net.IsOwner) return;
        GunView gun = guns.Held(powers.AimingHand);
        Fov = spotter.IsLooking ? spotter.LookFov
            : gun == null ? 0f
            : spotter.IsMountedOn(powers.AimingHand) ? spotter.MountFov
            : gun.HasScope ? gun.AimFov : 0f;
        raised = Fov > 0f ? raised + Time.deltaTime : 0f;
        bool on = raised > raiseTime;
        if (on == IsOn) return;
        IsOn = on;
        beams.SetScoped(on);
    }
}
