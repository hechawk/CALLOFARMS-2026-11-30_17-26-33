using UnityEngine;

// Looking through a gun's scope: the arms and gun disappear, and the HUD shows the inside of the scope. The zoom is in CameraEffects.
// Only does something for the player's own screen.
public class PlayerScope : MonoBehaviour
{
    [Tooltip("Seconds until the gun is up at the eye")]
    [SerializeField] private float raiseTime = 0.15f;

    private PlayerNetwork net;
    private PowerController powers;
    private PlayerGuns guns;
    private PowerBeams beams;
    private float raised;

    public bool IsOn { get; private set; }

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        powers = GetComponent<PowerController>();
        guns = GetComponent<PlayerGuns>();
        beams = GetComponent<PowerBeams>();
    }

    private void Update()
    {
        if (!net.IsOwner) return;
        GunView gun = guns.Held(powers.AimingHand);
        raised = gun != null && gun.HasScope ? raised + Time.deltaTime : 0f;
        bool on = raised > raiseTime;
        if (on == IsOn) return;
        IsOn = on;
        beams.SetScoped(on);
    }
}
