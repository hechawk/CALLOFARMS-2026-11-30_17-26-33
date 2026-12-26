using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// The Cigarette: steadier guns after a puff, and being invisible to enemies in their own smoke. The server decides both.
// Every player has it, because everyone else has to stop drawing whoever is hidden.
[DefaultExecutionOrder(1000)]   // after the animations have moved the hands, and after guns and items were put in them
public class PlayerSmoke : NetworkBehaviour
{
    [Tooltip("Breathed out after a puff. It points along Z and goes away by itself.")]
    [SerializeField] private ParticleSystem breath;
    [Tooltip("Seconds they can be seen after attacking or getting hurt")]
    [SerializeField] private float revealTime = 1f;
    [Tooltip("Seconds between the start of a puff and breathing out")]
    [SerializeField] private float breathDelay = 0.9f;
    [Tooltip("How bright the tip gets during a puff, compared to normal")]
    [SerializeField] private float puffGlow = 5f;

    private readonly NetworkVariable<bool> hidden = new();
    private readonly NetworkVariable<bool> steady = new();

    private PlayerNetwork net;
    private PlayerBody body;
    private PlayerLoadout loadout;
    private PlayerHeldItems items;
    private PowerController powers;
    private Movement movement;
    private Health health;
    private Tempo tempo;

    // Server only
    private SmokeHideout cloud;
    private float steadyLeft, seenUntil;

    // Every client
    private PuffEffect puff;
    private int puffSlot = -1;
    private bool searched, breathes;
    private float puffedAt = -10f;
    private readonly List<Renderer> notDrawn = new(), found = new();
    private readonly Renderer[] tips = new Renderer[2];   // the one others see, and the one in first person
    private MaterialPropertyBlock tipLook;

    private static readonly int Emission = Shader.PropertyToID("_EmissionColor");

    public bool IsHidden => hidden.Value;
    public bool IsSteady => steady.Value;
    public float KickShare => steady.Value && puff != null ? puff.kick : 1f;

    public static bool Hides(Component player) => player.TryGetComponent(out PlayerSmoke smoke) && smoke.IsHidden;

    private void Awake()
    {
        net = GetComponent<PlayerNetwork>();
        body = GetComponent<PlayerBody>();
        loadout = GetComponent<PlayerLoadout>();
        items = GetComponent<PlayerHeldItems>();
        powers = GetComponent<PowerController>();
        movement = GetComponent<Movement>();
        health = GetComponent<Health>();
        tempo = GetComponent<Tempo>();
        net.ClientEventReceived += OnPlayerEvent;
        health.ServerDamaged += OnServerDamaged;
    }

    public override void OnDestroy()
    {
        net.ClientEventReceived -= OnPlayerEvent;
        health.ServerDamaged -= OnServerDamaged;
        base.OnDestroy();
    }

    // Straight away, because turning into something else also switches off drawing, and that mustn't be undone afterwards
    public override void OnNetworkSpawn() => hidden.OnValueChanged += OnHiddenChanged;

    public override void OnNetworkDespawn()
    {
        hidden.OnValueChanged -= OnHiddenChanged;
        DrawAgain();
    }

    private void OnHiddenChanged(bool before, bool now)
    {
        if (!now) DrawAgain();
    }

    // ---------------- Server ----------------

    public void ServerPuff(PuffEffect effect)
    {
        if (!IsServer) return;
        steadyLeft = effect.seconds;
        steady.Value = true;
    }

    public void ServerBlew(SmokeHideout smoke)
    {
        cloud = smoke;
        seenUntil = 0f;
    }

    // For a moment, when they attack or get hurt
    public void ServerReveal()
    {
        if (!IsServer) return;
        seenUntil = Time.time + revealTime;
        hidden.Value = false;
    }

    private void OnServerDamaged(DamageInfo info, bool lethal) => ServerReveal();

    // Called for every use of a power
    public void ServerImprove(PowerContext ctx)
    {
        if (steady.Value && puff != null) ctx.spread *= puff.spread;
    }

    private void FixedUpdate()
    {
        if (!IsServer || !IsSpawned) return;
        if (steady.Value)
        {
            steadyLeft -= Time.fixedDeltaTime * tempo.Pace;
            if (steadyLeft <= 0f || health.IsDead) steady.Value = false;
        }
        hidden.Value = cloud != null && cloud.Contains(transform.position) && Time.time >= seenUntil && !health.IsDead && !movement.Transformed;
    }

    // ---------------- Every client ----------------

    private void OnPlayerEvent(PlayerEvent e, Vector3 data)
    {
        if (e != PlayerEvent.ShotFired || puffSlot < 0 || Mathf.RoundToInt(data.x) != puffSlot) return;
        puffedAt = Time.time;
        breathes = true;
    }

    private void LateUpdate()
    {
        if (!IsSpawned || !body.Applied) return;
        if (!searched) FindPuff();

        if (hidden.Value && !SeenByViewer()) StopDrawing();
        else DrawAgain();

        if (puffSlot < 0) return;
        if (breathes && Time.time >= puffedAt + breathDelay)
        {
            breathes = false;
            if (!health.IsDead) BreatheOut();
        }
        ShowTip(0);
        ShowTip(1);
    }

    private void FindPuff()
    {
        searched = true;
        for (int slot = 0; slot < 4; slot++)
        {
            Power power = PowerController.PowerAt(slot < 2 ? loadout.leftArm : loadout.rightArm, slot % 2);
            if (power == null || power.effects == null) continue;
            foreach (PowerEffect effect in power.effects)
                if (effect is PuffEffect found) { puff = found; puffSlot = slot; return; }
        }
    }

    // Themselves and their allies
    private bool SeenByViewer()
    {
        NetworkObject viewer = NetworkManager.LocalClient?.PlayerObject;
        return viewer == null || viewer == NetworkObject || PlayerTeam.Allied(viewer, this);
    }

    // Every frame, because guns and items come and go
    private void StopDrawing()
    {
        GetComponentsInChildren(false, found);
        foreach (Renderer r in found)
        {
            if (r.forceRenderingOff) continue;
            r.forceRenderingOff = true;
            notDrawn.Add(r);
        }
    }

    private void DrawAgain()
    {
        if (notDrawn.Count == 0) return;
        foreach (Renderer r in notDrawn)
            if (r != null) r.forceRenderingOff = false;
        notDrawn.Clear();
    }

    private void BreatheOut()
    {
        if (hidden.Value && !SeenByViewer()) return;
        Quaternion way = Quaternion.Euler(net.Pitch.Value + 8f, transform.eulerAngles.y, 0f);
        float size = transform.lossyScale.y;
        ParticleSystem made = Instantiate(breath, powers.EyePosition + way * new Vector3(0f, -0.12f, 0.25f) * size, way);
        made.transform.localScale = Vector3.one * size;
    }

    // Glows up while they breathe in
    private void ShowTip(int view)
    {
        HeldItem item = items.Item(puffSlot / 2, view == 1);
        if (item == null) return;
        if (tips[view] == null)
        {
            Transform tip = item.transform.Find("Model/Tip");
            if (tip == null) return;
            tips[view] = tip.GetComponent<Renderer>();
        }
        float puffing = Mathf.Sin(Mathf.Clamp01((Time.time - puffedAt) / breathDelay) * Mathf.PI);
        float glow = Mathf.Lerp(1f + 0.15f * Mathf.Sin(Time.time * 3f), puffGlow, puffing);
        tipLook ??= new MaterialPropertyBlock();
        tipLook.SetColor(Emission, tips[view].sharedMaterial.GetColor(Emission) * glow);
        tips[view].SetPropertyBlock(tipLook);
    }
}
