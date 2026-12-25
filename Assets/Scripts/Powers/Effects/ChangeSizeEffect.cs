using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Game/Effects/Change Size")]
public class ChangeSizeEffect : PowerEffect
{
    public float sizeChangeAmount = 0.1f;
    public float minScale = .1f;
    public float maxScale = 2f;

    public override void ServerApply(PowerContext ctx)
    {
        SizeModifiable.AimAtLoose(ctx);
        var seen = new HashSet<ISizeChangeable>();
        foreach (var go in ctx.targets)
        {
            var target = go.GetComponentInParent<ISizeChangeable>();
            if (target == null || !seen.Add(target)) continue;

            var info = new SizeInfo
            {
                sizeStep = sizeChangeAmount,
                maxSize = maxScale,
                minSize = minScale   // TEMPORARY change this with variables and later maybe add changeStep variable?
            };

            // A shield in the way changes size instead of the player
            if (target is Component c && c.TryGetComponent(out PlayerShield shield) && shield.ServerAbsorbResize(ctx.from, info)) continue;
            target.ServerChangeScale(info);
        }
    }
}