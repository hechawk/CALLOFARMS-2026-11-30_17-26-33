using UnityEngine;

// Puts the scope on the gun in the other hand, or takes it back. See PlayerSpotter.
[CreateAssetMenu(menuName = "Game/Effects/Scope Mount")]
public class ScopeMountEffect : PowerEffect
{
    [Header("What the gun gets while aiming through it")]
    [Tooltip("Field of view. Lower = zooms in more. Normal is 80.")]
    [Range(5f, 80f)] public float fov = 20f;
    [Tooltip("Damage is multiplied by this for hits that are far away")]
    public float farDamage = 1.5f;
    [Tooltip("Metres")]
    public float farFrom = 20f;
    [Tooltip("Spread is multiplied by this. Lower = more accurate")]
    [Range(0f, 1f)] public float spread = 0.5f;

    public override void ServerApply(PowerContext ctx)
    {
        if (!ctx.net.TryGetComponent(out PlayerSpotter spotter) || !spotter.ServerToggleMount()) ctx.cancelled = true;
    }
}
