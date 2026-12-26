using System.Collections.Generic;
using UnityEngine;

// Slows whatever was hit a bit more every time. Put a Ray Target before it, and use it on a Hold power.
[CreateAssetMenu(menuName = "Game/Effects/Slow")]
public class SlowEffect : PowerEffect
{
    [Tooltip("How much slower each use makes them, 0.05 = 5% of their normal speed")]
    [Range(0f, 1f)] public float amount = 0.05f;
    [Tooltip("They never get slower than this")]
    [Range(0.05f, 1f)] public float slowest = 0.35f;
    [Tooltip("Seconds after the last hit before they start to recover")]
    public float recoverDelay = 0.4f;
    [Tooltip("Seconds from standing still to full speed")]
    public float recoverTime = 3f;

    public override void ServerApply(PowerContext ctx)
    {
        SizeModifiable.AimAtLoose(ctx);
        var seen = new HashSet<Tempo>();
        foreach (GameObject hit in ctx.targets)
        {
            var target = hit.GetComponentInParent<Tempo>();
            if (target == null || !seen.Add(target)) continue;
            if (PlayerTeam.Allied(target, ctx.net)) continue;
            if (target.TryGetComponent(out PlayerShield shield) && shield.ServerCovers(ctx.from)) continue;
            target.ServerSlow(amount, slowest, recoverDelay, recoverTime);
        }
    }
}
