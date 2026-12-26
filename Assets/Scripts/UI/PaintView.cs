using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// Paint on the player's own screen, behind the rest of the HUD. It starts at the edges, and the middle is covered last.
public class PaintView : MonoBehaviour
{
    private const int Columns = 7, Rows = 4;
    private const float Height = 0.37f;      // of a splat, 1 = the whole screen. The shape doesn't fill its picture.
    private const float InTime = 0.1f, OutTime = 0.6f;
    private const float DripTime = 3.5f, Slide = 0.012f;

    private class Splat
    {
        public RectTransform rect, drip;
        public Image image, dripImage;
        public Vector2 spot, middle;
        public float size, dripAt, dripLength, age, shown;
    }

    private readonly List<Splat> splats = new();   // in the order they appear
    private PlayerPaint player;

    public int Showing { get; private set; }

    public static PaintView Create(Transform canvas, PlayerPaint player)
    {
        var rect = (RectTransform)new GameObject("Paint", typeof(RectTransform)).transform;
        rect.SetParent(canvas, false);
        rect.SetAsFirstSibling();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        var view = rect.gameObject.AddComponent<PaintView>();
        view.player = player;
        view.Build();
        return view;
    }

    private void Build()
    {
        for (int i = 0; i < Columns * Rows; i++)
        {
            var splat = new Splat { spot = new Vector2((i % Columns + 0.5f) / Columns, (i / Columns + 0.5f) / Rows) };
            splat.dripImage = NewImage("Drip", transform, player.ScreenDrip);
            splat.drip = splat.dripImage.rectTransform;
            splat.image = NewImage("Splat", transform, null);
            splat.rect = splat.image.rectTransform;
            splats.Add(splat);
        }
        Shuffle();
    }

    private static Image NewImage(string label, Transform parent, Sprite sprite)
    {
        var image = new GameObject(label, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        image.transform.SetParent(parent, false);
        image.sprite = sprite;
        image.raycastTarget = false;
        image.enabled = false;
        return image;
    }

    // The furthest from the middle first, but not exactly
    private void Shuffle()
    {
        var order = new Dictionary<Splat, float>();
        foreach (Splat splat in splats) order[splat] = Vector2.Distance(splat.spot, Vector2.one * 0.5f) + Random.Range(0f, 0.14f);
        splats.Sort((a, b) => order[b].CompareTo(order[a]));
    }

    private void Update()
    {
        if (player == null) return;
        bool clear = MatchManager.Instance != null && MatchManager.Instance.State.Value == MatchState.Ended;
        int wanted = clear ? 0 : Mathf.CeilToInt(player.Painted / PlayerPaint.Most * splats.Count - 0.01f);
        if (Showing == 0 && wanted > 0) Shuffle();

        Showing = 0;
        for (int i = 0; i < splats.Count; i++)
        {
            Splat splat = splats[i];
            bool on = i < wanted;
            if (on && splat.shown <= 0f) Throw(splat);
            splat.shown = Mathf.MoveTowards(splat.shown, on ? 1f : 0f, Time.deltaTime / (on ? InTime : OutTime));
            splat.image.enabled = splat.dripImage.enabled = splat.shown > 0f;
            if (splat.shown <= 0f) continue;
            Showing++;
            splat.age += Time.deltaTime;
            Place(splat, on);
        }
    }

    // A new one on the glass
    private void Throw(Splat splat)
    {
        splat.middle = splat.spot + new Vector2(Random.Range(-0.4f, 0.4f) / Columns, Random.Range(-0.4f, 0.4f) / Rows);
        splat.size = Height * Random.Range(0.8f, 1.25f);
        splat.dripAt = Random.Range(-0.12f, 0.12f);
        splat.dripLength = Random.Range(0.25f, 0.6f);
        splat.age = 0f;
        splat.image.sprite = player.ScreenSplats[Random.Range(0, player.ScreenSplats.Length)];
        splat.rect.localRotation = Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));
        Color.RGBToHSV(player.PaintedWith, out float h, out float s, out float v);
        splat.image.color = splat.dripImage.color = Color.HSVToRGB(h, s, Mathf.Clamp01(v * Random.Range(0.82f, 1f)));
    }

    private void Place(Splat splat, bool on)
    {
        float tall = ((RectTransform)transform).rect.height, wide = ((RectTransform)transform).rect.width;
        var at = new Vector2(splat.middle.x * wide, (splat.middle.y - Slide * splat.age) * tall);
        float size = splat.size * tall * (on ? Mathf.SmoothStep(0.4f, 1f, splat.shown) : 1f);
        Set(splat.rect, at, new Vector2(size, size));

        // Runs down out of the splat, slower and slower
        float run = 1f - Mathf.Pow(1f - Mathf.Clamp01(splat.age / DripTime), 2f);
        float length = size * (0.2f + splat.dripLength * run);
        Set(splat.drip, at + new Vector2(splat.dripAt * size, -size * 0.12f - length * 0.5f), new Vector2(size * 0.09f, length));

        Color color = splat.image.color;
        color.a = splat.shown;
        splat.image.color = splat.dripImage.color = color;
    }

    private static void Set(RectTransform rect, Vector2 at, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = Vector2.zero;
        rect.anchoredPosition = at;
        rect.sizeDelta = size;
    }
}
