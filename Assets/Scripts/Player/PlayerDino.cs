using Unity.Netcode;
using UnityEngine;

// The Dino Egg arm: whether its egg is in the hand, on the ground, hatched or gone.
// The server decides; every client shows it. Does nothing for players without a Dino Egg power.
[DefaultExecutionOrder(106)]   // after PlayerHeldItems
public class PlayerDino : NetworkBehaviour
{
    private enum State : byte { InHand, Egg, Hatched, Gone }

    private readonly NetworkVariable<State> state = new();
    private readonly NetworkVariable<byte> percent = new(100);

    private PlayerNetwork net;
    private PlayerBody body;
    private PlayerLoadout loadout;
    private PlayerHeldItems items;
    private bool searched, shownAway;

    // Server only
    private Dino dino;
    private float newEggAt;

    public DinoEggEffect Settings { get; private set; }
    public int Slot { get; private set; } = -1;   // the power slot the egg is on, or -1
    public float Worn => 1f - percent.Value / 100f;
    public bool HasEgg => Settings != null && state.Value == State.InHand;

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        body = GetComponent<PlayerBody>();
        loadout = GetComponent<PlayerLoadout>();
        items = GetComponent<PlayerHeldItems>();
    }

    private void FindEgg()
    {
        searched = true;
        for (int slot = 0; slot < 4; slot++)
        {
            Power power = PowerController.PowerAt(slot < 2 ? loadout.leftArm : loadout.rightArm, slot % 2);
            if (power == null || power.effects == null) continue;
            foreach (PowerEffect effect in power.effects)
                if (effect is DinoEggEffect egg) { Settings = egg; Slot = slot; return; }
        }
    }

    // ---------------- Server ----------------

    public void ServerPlaced(Dino egg, float size)
    {
        dino = egg;
        dino.ServerSetUp(this, Settings, size);
        state.Value = State.Egg;
    }

    // False if there's no egg on the ground
    public bool ServerHatch()
    {
        if (state.Value != State.Egg || dino == null) return false;
        dino.ServerHatch();
        state.Value = State.Hatched;
        return true;
    }

    // False if there's no dino
    public bool ServerCommand()
    {
        if (state.Value != State.Hatched || dino == null) return false;
        dino.ServerCommand();
        return true;
    }

    private void FixedUpdate()
    {
        if (!IsSpawned || !IsServer || Settings == null) return;

        if (dino != null && dino.IsSpawned) percent.Value = (byte)Mathf.CeilToInt(dino.Strength * 100f);
        else if (state.Value is State.Egg or State.Hatched)   // killed, or fell off the map
        {
            dino = null;
            percent.Value = 100;
            state.Value = State.Gone;
            float wait = GetComponent<PowerController>().CooldownFor(Settings.newEggTime);
            newEggAt = Time.time + wait;
            net.BroadcastEvent(PlayerEvent.PowerUsed, new Vector3(Slot, wait, 0f));   // countdown on the HUD
        }
        else if (state.Value == State.Gone && Time.time >= newEggAt) state.Value = State.InHand;
    }

    // ---------------- Every client ----------------

    private void Update()
    {
        if (!IsSpawned || !body.Applied) return;
        if (!searched) FindEgg();
        if (Settings == null) return;

        bool away = state.Value != State.InHand;
        if (away != shownAway && items.SetAway(Slot / 2, away)) shownAway = away;
    }
}
