using Unity.Netcode;
using UnityEngine;

// Which grenade the player is holding. The server picks it; every client shows its colour in the hand.
// Does nothing for players without a Grenade Throw power.
[DefaultExecutionOrder(106)]   // after PlayerHeldItems
public class PlayerGrenades : NetworkBehaviour
{
    private readonly NetworkVariable<byte> current = new();

    private PlayerBody body;
    private PlayerLoadout loadout;
    private PlayerHeldItems items;

    private GrenadeThrowEffect settings;
    private int hand;
    private bool searched;
    private int shown = -1;

    public int Current => current.Value;

    private void Awake()
    {
        body = GetComponent<PlayerBody>();
        loadout = GetComponent<PlayerLoadout>();
        items = GetComponent<PlayerHeldItems>();
    }

    // Any of them except the one they have now
    public bool ServerSwitch()
    {
        if (!IsServer || settings == null || settings.grenades.Length < 2) return false;
        int count = settings.grenades.Length;
        current.Value = (byte)((current.Value + Random.Range(1, count)) % count);
        return true;
    }

    private void Update()
    {
        if (!IsSpawned || !body.Applied) return;
        if (!searched) Find();
        if (settings == null || !items.Ready || shown == current.Value) return;

        if (shown >= 0) items.Redraw(hand);
        shown = current.Value;
        if (shown < settings.grenades.Length) items.SetMaterial(hand, settings.materialIndex, settings.grenades[shown].material);
    }

    private void Find()
    {
        searched = true;
        for (int slot = 0; slot < 4 && settings == null; slot++)
        {
            Power power = PowerController.PowerAt(slot < 2 ? loadout.leftArm : loadout.rightArm, slot % 2);
            if (power == null || power.effects == null) continue;
            foreach (PowerEffect effect in power.effects)
                if (effect is GrenadeThrowEffect grenades) { settings = grenades; hand = slot / 2; }
        }
        if (IsServer && settings != null && settings.grenades.Length > 0) current.Value = (byte)Random.Range(0, settings.grenades.Length);
    }
}
