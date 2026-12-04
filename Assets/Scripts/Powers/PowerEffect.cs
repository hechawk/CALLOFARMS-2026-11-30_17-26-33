using UnityEngine;

public abstract class PowerEffect : ScriptableObject
{
    public abstract void ServerApply(PowerContext ctx);   // server only
}