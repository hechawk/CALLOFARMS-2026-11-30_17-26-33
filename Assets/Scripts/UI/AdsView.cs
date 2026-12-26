using System.Collections.Generic;
using UnityEngine;

// The pop-up ads over the player's screen. A left click closes the newest one; the others go away by themselves.
public class AdsView : MonoBehaviour
{
    [Tooltip("One of these is picked for every ad. Their size is set here, so only the shape of the picture matters.")]
    [SerializeField] private RectTransform[] adPrefabs;
    [Tooltip("Height of an ad at normal size. 1 = the whole screen")]
    [SerializeField] private float height = 0.27f;
    [Tooltip("Seconds between one popping up and the next")]
    [SerializeField] private float stagger = 0.12f;
    [Tooltip("Seconds between closing one and the next")]
    [SerializeField] private float closeDelay = 0.2f;
    [SerializeField] private int most = 18;

    private const int Columns = 4, Rows = 3;
    private const float PopTime = 0.12f;

    private class Ad
    {
        public RectTransform rect;
        public float showAt, until;
    }

    private readonly List<Ad> ads = new();   // oldest first
    private PlayerAds player;
    private PowerController powers;
    private Health health;
    private float closeAgainAt;

    public int Showing { get; private set; }

    public void Bind(GameObject playerObject)
    {
        player = playerObject.GetComponent<PlayerAds>();
        powers = playerObject.GetComponent<PowerController>();
        health = playerObject.GetComponent<Health>();
        player.Covered += Cover;
        powers.LeftClicked += CloseOne;
    }

    private void OnDestroy()
    {
        if (player != null) player.Covered -= Cover;
        if (powers != null) powers.LeftClicked -= CloseOne;
    }

    // Spread over the screen, so there are gaps to look through
    private void Cover(int count, float size, float seconds)
    {
        var places = new List<int>();
        for (int i = 0; i < Columns * Rows; i++) places.Insert(Random.Range(0, places.Count + 1), i);

        float screen = (float)Screen.width / Screen.height;
        for (int i = 0; i < count && ads.Count < most; i++)
        {
            int place = places[i % places.Count];
            RectTransform prefab = adPrefabs[Random.Range(0, adPrefabs.Length)];
            RectTransform rect = Instantiate(prefab, transform);
            float shape = prefab.sizeDelta.x / prefab.sizeDelta.y;
            float tall = height * size * Random.Range(0.85f, 1.15f), wide = tall * shape / screen;
            var middle = new Vector2(
                (place % Columns + 0.5f + Random.Range(-0.2f, 0.2f)) / Columns,
                (place / Columns + 0.5f + Random.Range(-0.2f, 0.2f)) / Rows);
            var half = new Vector2(wide, tall) / 2f;
            rect.anchorMin = middle - half;
            rect.anchorMax = middle + half;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            rect.gameObject.SetActive(false);
            float showAt = Time.time + i * stagger;
            ads.Add(new Ad { rect = rect, showAt = showAt, until = showAt + seconds });
        }
    }

    private void CloseOne()
    {
        if (ads.Count == 0 || Time.time < closeAgainAt) return;
        for (int i = ads.Count - 1; i >= 0; i--)
        {
            if (Time.time < ads[i].showAt) continue;
            Remove(i);
            closeAgainAt = Time.time + closeDelay;
            return;
        }
    }

    private void Remove(int i)
    {
        Destroy(ads[i].rect.gameObject);
        ads.RemoveAt(i);
    }

    private void Update()
    {
        Showing = 0;
        if (ads.Count == 0) return;
        bool clear = health == null || health.IsDead || (MatchManager.Instance != null && MatchManager.Instance.State.Value == MatchState.Ended);
        for (int i = ads.Count - 1; i >= 0; i--)
        {
            Ad ad = ads[i];
            if (clear || Time.time >= ad.until) { Remove(i); continue; }
            if (Time.time < ad.showAt) continue;
            Showing++;
            if (!ad.rect.gameObject.activeSelf) ad.rect.gameObject.SetActive(true);
            ad.rect.localScale = Vector3.one * Mathf.SmoothStep(0.3f, 1f, (Time.time - ad.showAt) / PopTime);
        }
    }
}
