using UnityEngine;

// Shows enemies through walls to the user and their allies. See PlayerScanner.
[CreateAssetMenu(menuName = "Game/Effects/Scan")]
public class ScanEffect : PowerEffect
{
    [Tooltip("At normal size. Bigger players reach further.")]
    public float range = 25f;
    [Tooltip("Seconds they stay visible")]
    public float time = 4f;

    public override void ServerApply(PowerContext ctx) => ctx.net.GetComponent<PlayerScanner>().ServerScan(range * ctx.UserSize, time);
}
