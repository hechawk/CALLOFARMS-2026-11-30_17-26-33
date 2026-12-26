using System.Text;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using System.Collections.Generic;

public class GameHUD : MonoBehaviour
{
    [Header("Health (use the Slider or the Image, or both)")]
    [SerializeField] private Slider healthSlider;
    [SerializeField] private Image healthFill;      // Image Type = Filled
    [SerializeField] private TMP_Text healthText;

    [Header("Ammo")]
    [SerializeField] private TMP_Text ammoLeftText;
    [SerializeField] private TMP_Text ammoRightText;
    [Tooltip("Tells the player what they look like while disguised")]
    [SerializeField] private GameObject disguiseSign;
    [SerializeField] private TMP_Text disguiseText;
    [Tooltip("The inside of a scope, over the whole screen")]
    [SerializeField] private GameObject scopeView;
    [Header("Scope")]
    [Tooltip("Fills up while someone is being marked")]
    [SerializeField] private GameObject markBar;
    [SerializeField] private Image markFill;
    [SerializeField] private Color markedColor = new Color(1f, 0.4f, 0.05f);
    [Header("What a right click does (Gun-Gun, Scope)")]
    [SerializeField] private GameObject pickUpSign;
    [SerializeField] private TMP_Text pickUpText;
    [Header("Teams")]
    [Tooltip("Who you're in an alliance with, and for how long")]
    [SerializeField] private GameObject allySign;
    [SerializeField] private TMP_Text allyText;
    [Tooltip("Kills of team 1 and team 2, only shown when there are teams")]
    [SerializeField] private TMP_Text[] teamScoreTexts;
    [Header("Duel")]
    [SerializeField] private GameObject duelSign;
    [SerializeField] private TMP_Text duelText;
    [Tooltip("Counts down, and says who won")]
    [SerializeField] private TMP_Text duelBigText;

    [Header("Powers: LeftPower1, LeftPower2, RightPower1, RightPower2 (in that order)")]
    [SerializeField] private Graphic[] powerSlots = new Graphic[4];
    [SerializeField, Range(0f, 1f)] private float inactiveAlpha = 0.4f;

    [Header("Cooldown overlay (created automatically on each power slot)")]
    [SerializeField] private Color cooldownColor = new Color(0f, 0f, 0f, 0.65f);
    [SerializeField] private bool showCooldownText = true;

    [Header("Pop-Up Ads")]
    [SerializeField] private AdsView adsView;
    [Tooltip("While jammed: how far the crosshair jumps around, in parts of the screen height")]
    [SerializeField] private float jamJump = 0.06f;
    [Tooltip("Seconds between the jumps")]
    [SerializeField] private float jamStep = 0.09f;
    [SerializeField] private Color jamColor = new Color(1f, 0.25f, 0.3f);

    [Header("Match")]
    [SerializeField] private TMP_Text matchTimerText;
    [SerializeField] private TMP_Text killCountText;
    [SerializeField] private GameObject scoreboard;
    [SerializeField] private TMP_Text scoreboardText;
    [SerializeField] private GameObject endScreen;
    [SerializeField] private TMP_Text endText;

    [Header("Feedback")]
    [SerializeField] private GameObject crosshair;
    [SerializeField] private GameObject hitMarker;
    [SerializeField] private float hitMarkerSeconds = 0.25f;
    [Tooltip("How big it starts, before it snaps to its normal size")]
    [SerializeField] private float hitMarkerPop = 1.6f;
    [SerializeField] private GameObject damageIndicator;
    [SerializeField] private float damageFlashSeconds = 0.5f;
    [SerializeField] private GameObject deathOverlay;
    [SerializeField] private TMP_Text deathText;

    // Local player
    private Health health;
    private PowerController powers;
    private PlayerNetwork net;
    private PlayerLoadout loadout;
    private PlayerBody body;
    private Movement movement;
    private PlayerShield shield;
    private PlayerTurret turret;
    private PlayerDino dino;
    private PlayerDog dog;
    private PlayerHawk hawk;
    private PlayerZombies zombies;
    private PlayerCloner cloner;
    private PlayerToys toys;
    private PlayerDisguise disguise;
    private PlayerScope scope;
    private PlayerFoundGuns foundGuns;
    private PlayerSpotter spotter;
    private PlayerAds ads;
    private PlayerTeam team;
    private PlayerHealer healer;
    private PlayerFlag flag;
    private PlayerPaint paint;
    private PlayerWarp warp;
    private PlayerScanner scanner;
    private PlayerSmoke smoke;
    private int lastToys = -1;
    private Tempo tempo;
    private Image slowTint, healTint, safeTint, warpTint;
    private bool playerBound;
    private bool ammoReady;      // true once the loadout has been applied, so we know which powers use ammo

    // Match
    private bool matchBound;
    private bool scoresDirty = true;
    private bool endShown;
    private string lastKiller = "";

    // Cooldowns
    private Image[] cooldownFill;
    private TMP_Text[] cooldownLabel;
    private float[] cooldownEnd;
    private float[] cooldownLength;

    // Cached values, so text is only rewritten when something changed
    private int lastSeconds = -1, lastKills = -1, lastHand = -1, lastDeathSecs = -1;
    private float hitTimer, damageTimer, deathStart;
    private bool wasDead;
    private CanvasGroup damageGroup, hitGroup;
    private readonly StringBuilder sb = new();

    private readonly List<PlayerScore> sorted = new();

    private void Awake()
    {
        // Everything that should only appear on demand starts hidden
        Hide(crosshair); Hide(hitMarker); Hide(damageIndicator);
        Hide(deathOverlay); Hide(scoreboard); Hide(endScreen);

        if (damageIndicator != null)
        {
            damageGroup = damageIndicator.GetComponent<CanvasGroup>();
            if (damageGroup == null) damageGroup = damageIndicator.AddComponent<CanvasGroup>();
        }

        if (hitMarker != null)
        {
            hitGroup = hitMarker.GetComponent<CanvasGroup>();
            if (hitGroup == null) hitGroup = hitMarker.AddComponent<CanvasGroup>();
        }

        BuildCooldownOverlays();
    }

    private void Update()
    {
        if (!playerBound) TryBindPlayer();
        if (!matchBound) TryBindMatch();

        UpdateMatchTexts();
        UpdateScoreboardAndEnd();

        if (playerBound)
        {
            if (!ammoReady && body != null && body.Applied)
            {
                ammoReady = true;
                RefreshAmmo();
            }

            if (toys.Settings != null && toys.Loaded != lastToys)
            {
                lastToys = toys.Loaded;
                RefreshAmmo();
            }

            UpdatePowers();
            UpdateDisguise();
            UpdateDuel();
            UpdateAlly();
            UpdatePickUp();
            UpdateScanned();
            UpdateSmoke();
            UpdateTempo();
            UpdateCooldowns();
            UpdateDeath();
            UpdateCrosshair();
            UpdateJam();   // last, over the real values
        }

        UpdateFades();
    }

    // ------------------------------------------------------------------
    // Setup
    // ------------------------------------------------------------------

    // Builds a dark radial overlay (and a countdown number) on top of each power slot
    private void BuildCooldownOverlays()
    {
        int count = powerSlots.Length;
        cooldownFill = new Image[count];
        cooldownLabel = new TMP_Text[count];
        cooldownEnd = new float[count];
        cooldownLength = new float[count];

        // A filled Image needs a sprite, so make a plain white one
        var tex = Texture2D.whiteTexture;
        var sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));

        for (int i = 0; i < count; i++)
        {
            if (powerSlots[i] == null) continue;

            var go = new GameObject("Cooldown", typeof(RectTransform), typeof(Image));
            var rt = (RectTransform)go.transform;
            rt.SetParent(powerSlots[i].transform, false);
            Stretch(rt);

            var img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.type = Image.Type.Filled;
            img.fillMethod = Image.FillMethod.Radial360;
            img.fillOrigin = (int)Image.Origin360.Top;
            img.fillClockwise = true;     // flip this if you want the sweep the other way
            img.color = cooldownColor;
            img.raycastTarget = false;
            img.fillAmount = 0f;
            cooldownFill[i] = img;

            if (showCooldownText)
            {
                var tgo = new GameObject("CooldownText", typeof(RectTransform), typeof(TextMeshProUGUI));
                var trt = (RectTransform)tgo.transform;
                trt.SetParent(rt, false);
                Stretch(trt);

                var label = tgo.GetComponent<TextMeshProUGUI>();
                label.alignment = TextAlignmentOptions.Center;
                label.fontSize = 24;
                label.color = Color.white;
                label.raycastTarget = false;
                cooldownLabel[i] = label;
            }

            go.SetActive(false);   // only shown while a cooldown is running
        }
    }

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    // ------------------------------------------------------------------
    // Binding
    // ------------------------------------------------------------------

    private void UpdateDisguise()
    {
        if (disguiseSign == null) return;
        if (disguiseSign.activeSelf != disguise.IsOn) disguiseSign.SetActive(disguise.IsOn);
        if (disguise.IsPlayer) disguiseText.text = $"You look like {NameOf(disguise.CopiedPlayer)}";
        else if (disguise.IsObject) disguiseText.text = "Disguised";
    }

    private void UpdatePickUp()
    {
        FoundGun gun = foundGuns.InReach();
        string hint = gun != null ? $"Right click: {gun.Gun.gunName}" : spotter.Hint() ?? CallHint() ?? WallHint() ?? RaiseHint() ?? cloner.Hint();
        if (pickUpSign.activeSelf != (hint != null)) pickUpSign.SetActive(hint != null);
        if (hint != null && pickUpText.text != hint) pickUpText.text = hint;

        float marking = spotter.MarkProgress;
        if (markBar.activeSelf != (marking > 0f)) markBar.SetActive(marking > 0f);
        markFill.rectTransform.anchorMax = new Vector2(marking, 1f);
        markFill.color = marking >= 1f ? markedColor : Color.white;
    }

    // With a Team-Builder: who a right click would bring here
    private string CallHint()
    {
        if (!body.Applied || health.IsDead) return null;
        Power power = PowerController.PowerAt(powers.ActiveHand == 0 ? loadout.leftArm : loadout.rightArm, 1);
        if (power == null || power.effects == null || power.effects.Length == 0 || power.effects[0] is not CallAllyEffect call) return null;
        PlayerTeam ally = team.FindCallable(call.range * net.transform.lossyScale.y, Quaternion.Euler(net.Pitch.Value, net.transform.eulerAngles.y, 0f) * Vector3.forward);
        return ally != null ? $"Right click: bring {NameOf(ally.OwnerClientId)} here" : null;
    }

    // With a Wall Scanner: whether a right click would work here
    private bool canPass;
    private float nextPassCheck;

    private string WallHint()
    {
        if (!body.Applied || health.IsDead || !movement.CanAct) return null;
        Power power = PowerController.PowerAt(powers.ActiveHand == 0 ? loadout.leftArm : loadout.rightArm, 1);
        if (power == null || power.effects == null || power.effects.Length == 0 || power.effects[0] is not PassWallEffect pass) return null;
        if (Time.time >= nextPassCheck)
        {
            nextPassCheck = Time.time + 0.1f;
            canPass = pass.TryFind(movement, powers.EyePosition, Quaternion.Euler(net.Pitch.Value, net.transform.eulerAngles.y, 0f) * Vector3.forward, out _);
        }
        return canPass ? "Right click: go through the wall" : null;
    }

    // With a Zombie arm: whose body a left click would raise
    private string RaiseHint()
    {
        if (zombies.Settings == null || zombies.Slot / 2 != powers.ActiveHand || health.IsDead || !movement.CanAct) return null;
        Zombie found = zombies.FindBody(zombies.Settings, powers.EyePosition, Quaternion.Euler(net.Pitch.Value, net.transform.eulerAngles.y, 0f) * Vector3.forward);
        if (found == null) return null;
        int mine = 0;
        foreach (Zombie zombie in Zombie.All)
            if (zombie.IsUp && zombie.OwnerClientId == net.OwnerClientId) mine++;
        return mine >= zombies.Settings.most ? $"You already have {mine} zombies" : $"Left click: raise {NameOf(found.Who)}";
    }

    private GameObject scannedSign;

    private void UpdateScanned()
    {
        bool show = scanner.IsNoticing && !health.IsDead;
        if (scannedSign == null)
        {
            if (!show) return;
            scannedSign = Instantiate(allySign, allySign.transform.parent);   // looks the same, just below it
            scannedSign.name = "Scanned Sign";
            ((RectTransform)scannedSign.transform).anchoredPosition += Vector2.down * 70f;
            scannedSign.GetComponentInChildren<TMP_Text>(true).text = "<color=#5AE6FF>You've been scanned!</color>";
        }
        if (scannedSign.activeSelf != show) scannedSign.SetActive(show);
    }

    private GameObject smokeSign;
    private TMP_Text smokeText;

    // With a Cigarette: whether enemies can't see them, and whether the last puff still works
    private void UpdateSmoke()
    {
        bool show = (smoke.IsHidden || smoke.IsSteady) && !health.IsDead;
        if (smokeSign == null)
        {
            if (!show) return;
            smokeSign = Instantiate(allySign, allySign.transform.parent);
            smokeSign.name = "Smoke Sign";
            ((RectTransform)smokeSign.transform).anchoredPosition += Vector2.down * 140f;   // below the one for being scanned
            smokeText = smokeSign.GetComponentInChildren<TMP_Text>(true);
        }
        if (smokeSign.activeSelf != show) smokeSign.SetActive(show);
        if (!show) return;
        string text = !smoke.IsHidden ? "Steady aim" : smoke.IsSteady ? "Hidden, steady aim" : "Hidden";
        if (smokeText.text != text) smokeText.text = text;
    }

    private bool wasAllied;
    private float allyOverUntil;

    private void UpdateAlly()
    {
        PlayerTeam partner = team.Partner;
        bool allied = partner != null && !health.IsDead;
        if (wasAllied && !allied) allyOverUntil = Time.time + 2f;
        wasAllied = allied;

        bool show = allied || Time.time < allyOverUntil;
        if (allySign.activeSelf != show) allySign.SetActive(show);
        if (!show) return;

        string text = "<color=#FF6A5A>You're enemies again!</color>";
        if (allied)
        {
            string who = NameOf(partner.OwnerClientId);
            int left = Mathf.CeilToInt(team.AllianceSecondsLeft);
            text = !team.WasJoined ? $"{who} is your ally  {left}"
                 : team.FightsFor != 0 ? $"{who} put you on team {Teams.Colored(team.FightsFor, Teams.Name(team.FightsFor))}  {left}"
                 : $"{who} made you their ally  {left}";
        }
        if (allyText.text != text) allyText.text = text;
    }

    private float duelSeconds, moreTimeUntil;

    private void UpdateDuel()
    {
        DuelArena arena = DuelArena.Instance;
        DuelArena.Fighter me = default;
        bool on = arena != null && arena.TryGetFighter(net.NetworkObject, out me);
        if (duelSign.activeSelf != on)
        {
            duelSign.SetActive(on);
            duelSeconds = float.MaxValue;
            moreTimeUntil = 0f;
        }

        string big = "";
        if (on)
        {
            float left = arena.SecondsLeft, wait = arena.SecondsUntilFree(me);
            if (left > duelSeconds + 5f) moreTimeUntil = Time.time + 2.5f;   // two more joined
            duelSeconds = left;
            duelText.text = wait > 0f ? "Get ready" : $"Duel  {Mathf.Max(0, Mathf.CeilToInt(left))}" + (Time.time < moreTimeUntil ? "  <color=#FFD54A>more time!</color>" : "");
            big = me.won ? "You win!" : wait > 0f ? Mathf.CeilToInt(wait).ToString() : wait > -0.8f ? "Fight!" : "";
        }
        if (duelBigText.text != big) duelBigText.text = big;
    }

    private void TryBindPlayer()
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsListening) return;

        var obj = nm.LocalClient?.PlayerObject;
        if (obj == null) return;

        health = obj.GetComponent<Health>();
        powers = obj.GetComponent<PowerController>();
        net = obj.GetComponent<PlayerNetwork>();
        loadout = obj.GetComponent<PlayerLoadout>();
        body = obj.GetComponent<PlayerBody>();
        movement = obj.GetComponent<Movement>();
        shield = obj.GetComponent<PlayerShield>();
        turret = obj.GetComponent<PlayerTurret>();
        dino = obj.GetComponent<PlayerDino>();
        dog = obj.GetComponent<PlayerDog>();
        hawk = obj.GetComponent<PlayerHawk>();
        zombies = obj.GetComponent<PlayerZombies>();
        cloner = obj.GetComponent<PlayerCloner>();
        toys = obj.GetComponent<PlayerToys>();
        disguise = obj.GetComponent<PlayerDisguise>();
        scope = obj.GetComponent<PlayerScope>();
        foundGuns = obj.GetComponent<PlayerFoundGuns>();
        spotter = obj.GetComponent<PlayerSpotter>();
        ads = obj.GetComponent<PlayerAds>();
        team = obj.GetComponent<PlayerTeam>();
        healer = obj.GetComponent<PlayerHealer>();
        flag = obj.GetComponent<PlayerFlag>();
        paint = obj.GetComponent<PlayerPaint>();
        warp = obj.GetComponent<PlayerWarp>();
        scanner = obj.GetComponent<PlayerScanner>();
        smoke = obj.GetComponent<PlayerSmoke>();
        tempo = obj.GetComponent<Tempo>();
        if (health == null || net == null) return;

        health.Changed += OnHealthChanged;
        health.MaxChanged += RefreshHealth;
        net.ClientEventReceived += OnPlayerEvent;
        net.AmmoLeft.OnValueChanged += OnAmmoChanged;
        foundGuns.Changed += RefreshAmmo;
        net.AmmoRight.OnValueChanged += OnAmmoChanged;

        adsView.Bind(obj.gameObject);
        PaintView.Create(healthSlider != null ? healthSlider.GetComponentInParent<Canvas>().transform : transform, paint);
        playerBound = true;
        RefreshHealth();
        RefreshAmmo();   // hides both ammo texts until the loadout is applied
    }

    private void TryBindMatch()
    {
        var m = MatchManager.Instance;
        if (m == null) return;

        m.KillFeed += OnKill;
        m.Scores.OnListChanged += OnScoresChanged;
        matchBound = true;
    }

    private void OnDestroy()
    {
        if (health != null)
        {
            health.Changed -= OnHealthChanged;
            health.MaxChanged -= RefreshHealth;
        }

        if (net != null)
        {
            net.ClientEventReceived -= OnPlayerEvent;
            net.AmmoLeft.OnValueChanged -= OnAmmoChanged;
            foundGuns.Changed -= RefreshAmmo;
            net.AmmoRight.OnValueChanged -= OnAmmoChanged;
        }

        var m = MatchManager.Instance;
        if (matchBound && m != null)
        {
            m.KillFeed -= OnKill;
            m.Scores.OnListChanged -= OnScoresChanged;
        }
    }

    // ------------------------------------------------------------------
    // Player events
    // ------------------------------------------------------------------

    private void OnHealthChanged(int previous, int current)
    {
        RefreshHealth();
    }

    private void ShowDamage()
    {
        if (damageIndicator == null) return;
        damageTimer = damageFlashSeconds;
        damageGroup.alpha = 1f;
        damageIndicator.SetActive(true);
    }

    private void RefreshHealth()
    {
        float t = health.Max > 0 ? (float)health.Current.Value / health.Max : 0f;
        if (healthSlider != null) healthSlider.value = t;
        if (healthFill != null) healthFill.fillAmount = t;
        if (healthText != null) healthText.text = health.Current.Value.ToString();
    }

    private void OnAmmoChanged(int previous, int current) => RefreshAmmo();

    private void RefreshAmmo()
    {
        SetAmmoText(ammoLeftText, 0, net.AmmoLeft.Value);
        SetAmmoText(ammoRightText, 1, net.AmmoRight.Value);
    }

    // Shown only if a power in that hand uses ammo
    private void SetAmmoText(TMP_Text text, int hand, int current)
    {
        if (text == null) return;

        // The Toygun counts soldiers instead
        if (toys.Settings != null && toys.Slot / 2 == hand)
        {
            text.gameObject.SetActive(true);
            text.text = $"{toys.Loaded} / {toys.Settings.count}";
            return;
        }

        var p = ammoReady ? FirstAmmoPower(hand) : null;
        bool uses = p != null;

        if (text.gameObject.activeSelf != uses) text.gameObject.SetActive(uses);
        if (uses) text.text = $"{current} / {p.magazineSize}";
    }

    // The two powers in a hand share one magazine, so the first ammo power decides its size
    private Power FirstAmmoPower(int hand)
    {
        if (loadout == null) return null;

        var part = hand == 0 ? loadout.leftArm : loadout.rightArm;
        if (part == null || part.powers == null) return null;

        foreach (var p in part.powers)
            if (p != null && p.usesAmmo) return p;
        return null;
    }

    private void OnPlayerEvent(PlayerEvent e, Vector3 data)
    {
        if (e == PlayerEvent.Hit && hitMarker != null)
        {
            hitTimer = hitMarkerSeconds;   // another hit starts it again
            ShowHitMarker();
            hitMarker.SetActive(true);
        }
        else if (e == PlayerEvent.ReloadStarted)
        {
            int hand = Mathf.RoundToInt(data.x) / 2;   // the event sends a slot, 0-1 left hand and 2-3 right
            var text = hand == 0 ? ammoLeftText : ammoRightText;
            if (text != null && text.gameObject.activeSelf)
                text.text = "RELOADING";               // replaced when the ammo value changes
        }
        else if (e == PlayerEvent.Damaged) ShowDamage();   // not from the health value, which also drops when shrinking
        else if (e == PlayerEvent.PowerUsed)
        {
            int slot = Mathf.RoundToInt(data.x);
            float cooldown = data.y;

            if (slot < 0 || slot >= cooldownEnd.Length || cooldownFill[slot] == null) return;

            cooldownLength[slot] = cooldown;
            cooldownEnd[slot] = Time.time + cooldown;   // starts when the message arrives, so a little late by your ping
            cooldownFill[slot].gameObject.SetActive(true);
        }
    }

    // ------------------------------------------------------------------
    // Match events
    // ------------------------------------------------------------------

    private void OnKill(ulong killer, ulong victim)
    {
        if (victim != NetworkManager.Singleton.LocalClientId) return;

        lastKiller = killer == ulong.MaxValue ? "the world" : NameOf(killer);
        lastDeathSecs = -1;   // redraw, in case the death text was already showing the previous killer
    }

    private void OnScoresChanged(NetworkListEvent<PlayerScore> e) => scoresDirty = true;

    // ------------------------------------------------------------------
    // Per-frame updates (each one only touches UI when a value changes)
    // ------------------------------------------------------------------

    private void UpdateMatchTexts()
    {
        var m = MatchManager.Instance;
        if (m == null) return;

        int secs = m.SecondsLeft.Value;
        if (matchTimerText != null && secs != lastSeconds)
        {
            lastSeconds = secs;
            matchTimerText.text = $"{secs / 60}:{secs % 60:00}";
        }

        int kills = KillsOf(NetworkManager.Singleton.LocalClientId);
        if (killCountText != null && kills != lastKills)
        {
            lastKills = kills;
            killCountText.text = m.HasTeams ? $"Kills: {kills}" : $"Kills: {kills} / {m.KillLimit}";
        }

        for (int i = 0; i < teamScoreTexts.Length; i++)
        {
            TMP_Text text = teamScoreTexts[i];
            if (text.gameObject.activeSelf != m.HasTeams) text.gameObject.SetActive(m.HasTeams);
            if (!m.HasTeams) continue;
            byte t = (byte)(i + 1);
            string score = Teams.Colored(t, i == 0 ? $"{Teams.Name(t)}  <b>{m.KillsOf(t)}</b>" : $"<b>{m.KillsOf(t)}</b>  {Teams.Name(t)}");
            if (text.text != score) text.text = score;
        }
    }

    private void UpdateScoreboardAndEnd()
    {
        var m = MatchManager.Instance;
        if (m == null) return;

        // Tab held = show the scoreboard
        bool show = Keyboard.current != null && Keyboard.current.tabKey.isPressed
                    && m.State.Value != MatchState.Ended;

        if (scoreboard != null && scoreboard.activeSelf != show) scoreboard.SetActive(show);
        if (show && scoresDirty && scoreboardText != null)
        {
            scoreboardText.text = BuildScoreText();
            scoresDirty = false;
        }

        // Match over
        if (m.State.Value == MatchState.Ended && !endShown)
        {
            endShown = true;
            if (endScreen != null) endScreen.SetActive(true);
            if (endText != null)
            {
                ulong w = m.WinnerClientId.Value;
                byte t = m.WinnerTeam.Value;
                string result = m.HasTeams ? (t == 0 ? "It's a draw!" : Teams.Colored(t, $"Team {Teams.Name(t)} wins!"))
                              : w == ulong.MaxValue ? "No winner" : $"{NameOf(w)} wins!";
                endText.text = result
                               + "\n\n<align=left>" + BuildScoreText() + "</align>\nReturning to lobby...";
            }
        }
    }

    private void UpdatePowers()
    {
        if (powers == null) return;

        bool both = loadout != null && loadout.TwoHanded;
        if (both && !keysShown) ShowKeys();
        int hand = both ? 2 : powers.ActiveHand;
        if (hand == lastHand) return;
        lastHand = hand;

        for (int i = 0; i < powerSlots.Length; i++)
        {
            if (powerSlots[i] == null) continue;
            var c = powerSlots[i].color;
            c.a = (both || i / 2 == hand) ? 1f : inactiveAlpha;   // slots 0-1 = left hand, 2-3 = right hand
            powerSlots[i].color = c;
        }
    }

    // With a two-handed arm every power has its own button
    private bool keysShown;

    private void ShowKeys()
    {
        keysShown = true;
        string[] keys = { "Q", "E", "LMB", "RMB" };
        for (int i = 0; i < powerSlots.Length; i++)
        {
            if (powerSlots[i] == null) continue;
            var label = new GameObject("Key", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
            var rt = label.rectTransform;
            rt.SetParent(powerSlots[i].transform, false);
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(120f, 34f);
            label.text = keys[i];
            label.fontSize = 26;
            label.alignment = TextAlignmentOptions.Top;
            label.raycastTarget = false;
        }
    }

    // A violet screen while time is slowed or stopped for the player, so they know why
    private void UpdateTempo()
    {
        if (tempo.Stopped)   // cooldowns wait too
            for (int i = 0; i < cooldownEnd.Length; i++) cooldownEnd[i] += Time.deltaTime;

        ShowTint(ref slowTint, "Slow Tint", new Color(0.55f, 0.35f, 1f), tempo.Stopped ? 0.35f : 0.25f * (1f - tempo.Pace));
        ShowTint(ref healTint, "Heal Tint", new Color(0.2f, 1f, 0.35f), healer.IsBeingHealed ? 0.14f : 0f);
        ShowTint(ref safeTint, "Safe Tint", Color.white, flag.IsProtected ? 0.16f : 0f);
        ShowTint(ref warpTint, "Warp Tint", new Color(0.75f, 0.4f, 1f), warp.IsFlashing ? 0.8f : 0f);
    }

    private void ShowTint(ref Image tint, string label, Color color, float wanted)
    {
        if (tint == null)
        {
            if (wanted <= 0f) return;
            tint = new GameObject(label, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            var rt = (RectTransform)tint.transform;
            rt.SetParent(healthSlider != null ? healthSlider.GetComponentInParent<Canvas>().transform : transform, false);
            rt.SetAsFirstSibling();   // behind the rest of the HUD
            Stretch(rt);
            tint.raycastTarget = false;
            tint.color = Color.clear;
        }
        color.a = Mathf.MoveTowards(tint.color.a, wanted, Time.deltaTime * 2f);
        tint.color = color;
        tint.enabled = color.a > 0f;
    }

    private void UpdateCooldowns()
    {
        for (int i = 0; i < cooldownFill.Length; i++)
        {
            var fill = cooldownFill[i];
            if (fill == null) continue;

            // Fills up as the shield, turret, dino, dog or hawk wears down or the HP-Gun gets hot, or when the Toygun is empty
            float worn = toys.Slot == i && toys.Loaded == 0 ? 1f : shield != null && shield.Slot == i ? shield.Worn : turret != null && turret.Slot == i ? turret.Worn : dino != null && dino.Slot == i ? dino.Worn : dog != null && dog.Slot == i ? dog.Worn : hawk != null && hawk.Slot == i ? hawk.Worn : healer.Slot == i ? healer.Heat : flag.Slot == i ? flag.Worn : paint.Slot == i ? paint.Worn : 0f;
            if (worn > 0f && Time.time >= cooldownEnd[i])
            {
                fill.gameObject.SetActive(true);
                fill.fillAmount = worn;
                if (cooldownLabel[i] != null) cooldownLabel[i].text = "";
                continue;
            }
            if (!fill.gameObject.activeSelf) continue;

            float left = cooldownEnd[i] - Time.time;
            if (left <= 0f)
            {
                fill.gameObject.SetActive(false);
                continue;
            }

            fill.fillAmount = left / cooldownLength[i];

            if (cooldownLabel[i] != null)
                cooldownLabel[i].text = left >= 10f ? Mathf.CeilToInt(left).ToString() : left.ToString("0.0");
        }
    }

    private void UpdateDeath()
    {
        bool dead = health.IsDead;
        if (dead && !wasDead) { deathStart = Time.time; lastDeathSecs = -1; }
        wasDead = dead;

        if (deathOverlay != null && deathOverlay.activeSelf != dead) deathOverlay.SetActive(dead);

        if (dead && deathText != null)
        {
            float delay = MatchManager.Instance != null ? MatchManager.Instance.RespawnDelay : 3f;
            int left = Mathf.CeilToInt(Mathf.Max(0f, deathStart + delay - Time.time));
            if (left != lastDeathSecs)
            {
                lastDeathSecs = left;
                deathText.text = $"Killed by {lastKiller}\n{(zombies.IsRising ? "Rising as a zombie" : "Respawning")} in {left}";
            }
        }
    }

    private void UpdateCrosshair()
    {
        if (crosshair == null) return;

        bool ended = MatchManager.Instance != null && MatchManager.Instance.State.Value == MatchState.Ended;
        bool aiming = powers != null && powers.AimingHand >= 0;   // the gun's sights take over
        bool show = !health.IsDead && !ended && !aiming && !scope.IsOn && !movement.Transformed;
        if (crosshair.activeSelf != show) crosshair.SetActive(show);
        if (scopeView.activeSelf != scope.IsOn) scopeView.SetActive(scope.IsOn);
    }

    // Nonsense instead of the real values while someone jams the HUD
    private bool jamShown;
    private float jamNext, jamHealth;
    private readonly string[] jamText = new string[8];
    private Vector3 crosshairHome, crosshairJump;
    private Color healthColor, ammoLeftColor, ammoRightColor;

    private void UpdateJam()
    {
        bool on = ads.IsJammed;
        if (on != jamShown)
        {
            jamShown = on;
            if (on)
            {
                crosshairHome = crosshair.transform.localPosition;
                healthColor = healthText.color; ammoLeftColor = ammoLeftText.color; ammoRightColor = ammoRightText.color;
                healthText.color = ammoLeftText.color = ammoRightText.color = jamColor;
                jamNext = 0f;
            }
            else
            {
                crosshair.transform.localPosition = crosshairHome;
                healthText.color = healthColor; ammoLeftText.color = ammoLeftColor; ammoRightText.color = ammoRightColor;
                RefreshHealth();
                RefreshAmmo();
            }
        }
        if (!on) return;

        if (Time.time >= jamNext)
        {
            jamNext = Time.time + jamStep;
            jamHealth = Random.value;
            for (int i = 0; i < jamText.Length; i++) jamText[i] = Nonsense(i < 2 ? 5 : 3);
            crosshairJump = (Vector3)Random.insideUnitCircle * (jamJump * ((RectTransform)crosshair.transform.parent).rect.height);
        }

        if (healthSlider != null) healthSlider.value = jamHealth;
        if (healthFill != null) healthFill.fillAmount = jamHealth;
        healthText.text = jamText[2];
        ammoLeftText.text = jamText[0];
        ammoRightText.text = jamText[1];
        crosshair.transform.localPosition = crosshairHome + crosshairJump;

        for (int i = 0; i < cooldownFill.Length; i++)   // UpdateCooldowns puts them right again
        {
            if (cooldownFill[i] == null) continue;
            cooldownFill[i].gameObject.SetActive(true);
            cooldownFill[i].fillAmount = Mathf.Repeat(jamHealth + i * 0.37f, 1f);
            if (cooldownLabel[i] != null) cooldownLabel[i].text = jamText[4 + i];
        }
    }

    private string Nonsense(int length)
    {
        const string signs = "0123456789#?!%&$/";
        sb.Clear();
        for (int i = 0; i < length; i++) sb.Append(signs[Random.Range(0, signs.Length)]);
        return sb.ToString();
    }

    // Pops in during the first third, fades out during the last half
    private void ShowHitMarker()
    {
        float t = 1f - hitTimer / hitMarkerSeconds;
        hitMarker.transform.localScale = Vector3.one * Mathf.Lerp(hitMarkerPop, 1f, t * 3f);
        hitGroup.alpha = Mathf.Clamp01((1f - t) * 2f);
    }

    private void UpdateFades()
    {
        if (hitTimer > 0f)
        {
            hitTimer -= Time.deltaTime;
            if (hitTimer <= 0f) hitMarker.SetActive(false);
            else ShowHitMarker();
        }

        if (damageTimer > 0f)
        {
            damageTimer -= Time.deltaTime;
            damageGroup.alpha = Mathf.Clamp01(damageTimer / damageFlashSeconds);
            if (damageTimer <= 0f) damageIndicator.SetActive(false);
        }
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private string BuildScoreText()
    {
        var m = MatchManager.Instance;

        sorted.Clear();
        for (int i = 0; i < m.Scores.Count; i++) sorted.Add(m.Scores[i]);
        sorted.Sort((a, b) => b.kills != a.kills
            ? b.kills.CompareTo(a.kills)      // most kills first
            : a.deaths.CompareTo(b.deaths));  // then fewest deaths

        ulong me = NetworkManager.Singleton.LocalClientId;

        sb.Clear();
        sb.AppendLine("<b>PLAYER<pos=60%>KILLS<pos=80%>DEATHS</b>");
        if (!m.HasTeams) AddRows(0, me);
        for (byte t = 1; m.HasTeams && t <= Teams.Count; t++)
        {
            sb.AppendLine($"<b>{Teams.Colored(t, $"Team {Teams.Name(t)}<pos=60%>{m.KillsOf(t)}")}</b>");
            AddRows(t, me);
        }
        return sb.ToString();
    }

    private void AddRows(byte ofTeam, ulong me)
    {
        foreach (var s in sorted)
        {
            if (s.team != ofTeam) continue;
            string row = $"{(ofTeam == 0 ? "" : "  ")}{NameOf(s.clientId)}<pos=60%>{s.kills}<pos=80%>{s.deaths}";
            sb.AppendLine(s.clientId == me ? $"<color=#FFD54A>{row}</color>" : row);
        }
    }

    private int KillsOf(ulong clientId)
    {
        var m = MatchManager.Instance;
        for (int i = 0; i < m.Scores.Count; i++)
            if (m.Scores[i].clientId == clientId) return m.Scores[i].kills;
        return 0;
    }

    // Placeholder until you have real names (e.g. from Steam)
    public static string NameOf(ulong clientId) => $"Player {clientId + 1}";

    private static void Hide(GameObject go)
    {
        if (go != null) go.SetActive(false);
    }
}