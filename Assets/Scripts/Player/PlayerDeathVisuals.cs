using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class PlayerDeathVisuals : MonoBehaviour
{
    [Tooltip("Long enough for the death animation to finish")]
    [SerializeField] private float hideDelay = 1.6f;

    private Health health;
    private Coroutine pendingHide;
    private readonly List<Renderer> hidden = new();
    private bool isHidden;

    private void Awake()
    {
        health = GetComponent<Health>();
        health.Changed += OnHealthChanged;
    }

    private void OnDestroy()
    {
        if (health != null) health.Changed -= OnHealthChanged;
    }

    private void OnHealthChanged(int previous, int current)
    {
        if (current > 0)
        {
            if (pendingHide != null) StopCoroutine(pendingHide);
            pendingHide = null;
            Show();
        }
        else if (pendingHide == null && !isHidden)
        {
            pendingHide = StartCoroutine(HideAfterAnimation());
        }
    }

    private IEnumerator HideAfterAnimation()
    {
        yield return new WaitForSeconds(hideDelay);
        pendingHide = null;
        if (!TryGetComponent(out PlayerZombies zombies) || !zombies.IsRising) Hide();   // they get up again right here
    }

    private void Hide()
    {
        if (isHidden) return;
        isHidden = true;

        // Looked up at death time, because the body parts are attached after spawn
        foreach (var r in GetComponentsInChildren<Renderer>(false))
        {
            if (!r.enabled) continue;
            hidden.Add(r);
            r.enabled = false;
        }
    }

    private void Show()
    {
        if (!isHidden) return;
        isHidden = false;

        foreach (var r in hidden)
            if (r != null) r.enabled = true;
        hidden.Clear();
    }
}