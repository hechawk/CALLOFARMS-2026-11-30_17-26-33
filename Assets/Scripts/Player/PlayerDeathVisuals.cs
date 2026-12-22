using System.Collections.Generic;
using UnityEngine;

public class PlayerDeathVisuals : MonoBehaviour
{
    private Health health;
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
        if (current <= 0) Hide(); else Show();   // also covers someone who joined while this player was already dead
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