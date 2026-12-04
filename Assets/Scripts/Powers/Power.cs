using UnityEngine;

public enum TriggerMode : byte { Press, Hold }   // Press = once per click, Hold = repeats while held

[CreateAssetMenu(menuName = "Game/Power")]
public class Power : ScriptableObject
{
    public ushort id;                 // stable, never reused; this is what goes over the network
    public string displayName;
    public Sprite icon;
    public GameObject viewPrefab;     // model, muzzle point, sounds; no networking on it

    [Header("Use")]
    public TriggerMode trigger = TriggerMode.Press;
    public float cooldown = 0.5f;
    public int cost = 0;              // ammo or mana per use, 0 = free

    [Header("Ammo")]
    public bool usesAmmo;
    public int magazineSize = 30;
    public float reloadTime = 1.5f;
    public int pellets = 1;

    [Header("Behaviour")]
    public PowerEffect[] effects;     // run in order, e.g. RayTarget then DamageEffect

    // Server only. The controller calls this once it decides the power fires.
    public void ServerUse(PowerContext ctx)
    {
        foreach (var e in effects) e.ServerApply(ctx);
    }
}