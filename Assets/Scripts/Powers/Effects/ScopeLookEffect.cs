using UnityEngine;

// Look through the scope for as long as the button is held. Use it on a power with the Hold trigger and a short cooldown.
// Keeping an enemy in the middle marks them: the player then sees them through walls for a while. See PlayerSpotter.
[CreateAssetMenu(menuName = "Game/Effects/Scope Look")]
public class ScopeLookEffect : PowerEffect
{
    [Tooltip("Field of view through the scope. Lower = zooms in more. Normal is 80.")]
    [Range(5f, 80f)] public float fov = 20f;
    [Tooltip("Walking speed while looking through it. 1 = normal")]
    [Range(0.1f, 1f)] public float walkSpeed = 0.5f;

    [Header("Marking")]
    [Tooltip("Seconds an enemy has to be in the middle")]
    public float markTime = 1f;
    [Tooltip("Seconds they stay marked")]
    public float markedFor = 5f;
    public float range = 150f;
    [Tooltip("How far off the middle still counts, in degrees")]
    public float angle = 1.5f;

    public override void ServerApply(PowerContext ctx)
    {
        if (!ctx.net.TryGetComponent(out PlayerSpotter spotter) || !spotter.ServerLook()) ctx.cancelled = true;
    }
}
