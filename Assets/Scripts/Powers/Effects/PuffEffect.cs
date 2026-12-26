using UnityEngine;

// A puff of the Cigarette: for a while the user's guns are more accurate when aimed, and kick less. See PlayerSmoke.
[CreateAssetMenu(menuName = "Game/Effects/Puff")]
public class PuffEffect : PowerEffect
{
    [Tooltip("Seconds it works")]
    [Min(0.1f)] public float seconds = 6f;
    [Tooltip("Spread of an aimed gun is multiplied by this. Lower = more accurate")]
    [Range(0f, 1f)] public float spread = 0.3f;
    [Tooltip("Recoil is multiplied by this")]
    [Range(0f, 1f)] public float kick = 0.4f;

    public override void ServerApply(PowerContext ctx) => ctx.net.GetComponent<PlayerSmoke>().ServerPuff(this);
}
