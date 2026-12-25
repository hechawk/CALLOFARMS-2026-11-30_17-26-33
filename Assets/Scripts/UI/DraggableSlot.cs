using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

public class DraggableSlot : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    [Tooltip("Put the slot back in the inventory when released. Untick to leave it where it was dropped.")]
    [SerializeField] private bool returnOnRelease = true;

    public BodyPart Part { get; private set; }

    private RectTransform dropArea;
    private Action<BodyPart, Vector2> onEquip;
    private Func<BodyPart, Vector2, string> hint;
    private TMP_Text label;

    private RectTransform rect;
    private CanvasGroup group;
    private Canvas rootCanvas;

    private Transform originalParent;
    private int originalSiblingIndex;
    private Vector2 originalAnchoredPosition;
    private Vector3 grabOffset;

    // dropArea: a UI rect covering the player model. onEquip: called when released inside it, with where on the screen.
    // hint: what the label says while it's held over the player.
    public void Init(BodyPart part, RectTransform dropArea, Action<BodyPart, Vector2> onEquip, TMP_Text label, Func<BodyPart, Vector2, string> hint)
    {
        Part = part;
        this.dropArea = dropArea;
        this.onEquip = onEquip;
        this.label = label;
        this.hint = hint;
    }

    private void Awake()
    {
        rect = (RectTransform)transform;
        group = GetComponent<CanvasGroup>();
        if (group == null) group = gameObject.AddComponent<CanvasGroup>();
    }

    public void OnBeginDrag(PointerEventData e)
    {
        rootCanvas = GetComponentInParent<Canvas>().rootCanvas;

        originalParent = rect.parent;
        originalSiblingIndex = rect.GetSiblingIndex();
        originalAnchoredPosition = rect.anchoredPosition;

        rect.SetParent(rootCanvas.transform, true);
        rect.SetAsLastSibling();
        group.blocksRaycasts = false;

        grabOffset = rect.position - PointerWorld(e);
    }

    public void OnDrag(PointerEventData e)
    {
        rect.position = PointerWorld(e) + grabOffset;
        label.text = IsOverPlayer(e) ? hint(Part, e.position) : Part.displayName;
    }

    public void OnEndDrag(PointerEventData e)
    {
        group.blocksRaycasts = true;
        label.text = Part.displayName;

        if (IsOverPlayer(e)) onEquip?.Invoke(Part, e.position);

        if (returnOnRelease && rect.parent == rootCanvas.transform)
        {
            rect.SetParent(originalParent, false);
            rect.SetSiblingIndex(originalSiblingIndex);
            rect.anchoredPosition = originalAnchoredPosition;
        }
    }

    private bool IsOverPlayer(PointerEventData e) =>
        dropArea != null && RectTransformUtility.RectangleContainsScreenPoint(dropArea, e.position, e.pressEventCamera);

    private Vector3 PointerWorld(PointerEventData e)
    {
        RectTransformUtility.ScreenPointToWorldPointInRectangle(
            (RectTransform)rootCanvas.transform, e.position, e.pressEventCamera, out var world);
        return world;
    }
}