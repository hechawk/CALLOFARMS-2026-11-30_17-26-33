using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Game/Effects/Change Size")]
public class ChangeSizeEffect : PowerEffect
{
    public float sizeChangeAmount = 0.1f;

    public override void ServerApply(PowerContext ctx)
    {
        foreach (var target in ctx.targets)
        {
            target.transform.localScale += new Vector3(sizeChangeAmount, sizeChangeAmount, sizeChangeAmount);
        }
    }
}