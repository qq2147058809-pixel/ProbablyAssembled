using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PCExpansion;

// Only the icon starts a drag; Take and ordinary row clicks keep their handlers.
internal sealed class ProductionStorageRowDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    private WorkroomDriver owner = null!;
    private Func<string> recordId = null!;
    private Func<long> recordEpoch = null!;
    private Func<bool> allowed = null!;
    private Action cancelClick = null!;
    private Image sourceIcon = null!;
    private ProductionStoredDragGesture? gesture;
    internal void Bind(WorkroomDriver driver, Func<string> id, Func<long> generation, Func<bool> enabled, Image icon, Action cancelRowClick)
    { owner = driver; recordId = id; recordEpoch = generation; allowed = enabled; sourceIcon = icon; cancelClick = cancelRowClick; }
    public void OnBeginDrag(PointerEventData data)
    {
        if (data.button != PointerEventData.InputButton.Left) return;
        cancelClick();
        if (!allowed() || !ReferenceEquals(owner, WorkroomDriver.Current) ||
            !owner.Storage.State.Ready || owner.Storage.Busy || !WorkroomNativeContext.InventoryTransferAllowed()) return;
        var epoch = recordEpoch();
        var source = owner.Storage.State.Find(recordId());
        if (epoch != owner.Storage.State.Epoch || source?.Place != "box") return;
        var canvas = UiElements.NewCanvas("PCExpansion.ProductionDrag", 32730);
        if (gesture != null) gesture.Cancel();
        var ghost = new GameObject("ProductionStoredItemDrag", typeof(RectTransform), typeof(CanvasGroup), typeof(Image));
        ghost.transform.SetParent(canvas.transform, false); ghost.transform.SetAsLastSibling();
        ghost.GetComponent<CanvasGroup>().blocksRaycasts = false;
        var icon = ghost.GetComponent<Image>(); icon.sprite = sourceIcon.sprite; icon.preserveAspect = true; icon.raycastTarget = false;
        icon.color = new Color(1, 1, 1, .8f);
        ghost.GetComponent<RectTransform>().sizeDelta = new Vector2(32, 32);
        gesture = ghost.AddComponent<ProductionStoredDragGesture>();
        gesture.Begin(owner, source, epoch, canvas, data.position); owner.UiState.MarkConsumed();
    }
    public void OnDrag(PointerEventData data) { if (gesture != null) gesture.Move(data.position); }
    public void OnEndDrag(PointerEventData data)
    { if (gesture != null && data.button == PointerEventData.InputButton.Left) gesture.Finish(data.position); gesture = null; }
    // A catalog redraw/closed source row does not own the held gesture. Its
    // canvas-hosted ghost retains the exact record until release or cancellation.
    private void OnDisable() => gesture = null;
}

internal sealed class ProductionStoredDragGesture : MonoBehaviour
{
    private WorkroomDriver owner = null!;
    private WorkroomStorageState.Record record = null!;
    private long epoch;
    private Canvas canvas = null!;
    private bool ended;
    internal void Begin(WorkroomDriver driver, WorkroomStorageState.Record source, long generation, Canvas root, Vector2 point)
    { owner = driver; record = source; epoch = generation; canvas = root; Move(point); }
    private bool Current => owner != null && ReferenceEquals(owner, WorkroomDriver.Current) &&
        owner.Storage.State.Epoch == epoch && ReferenceEquals(owner.Storage.State.Find(record.Id), record) && record.Place == "box";
    internal void Move(Vector2 point)
    {
        if (ended || canvas == null) return;
        var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)canvas.transform, point, camera, out var local))
            ((RectTransform)transform).anchoredPosition = local;
    }
    private void Update()
    {
        if (ended) return;
        if (!Current || Input.GetKeyDown(KeyCode.Escape)) { Cancel(); return; }
        Move(Input.mousePosition);
        if (Input.GetMouseButtonUp(0)) Finish(Input.mousePosition);
        else if (!Input.GetMouseButton(0)) Cancel();
    }
    internal void Finish(Vector2 point)
    {
        if (ended) return;
        ended = true;
        try { if (Current) ProductionCycleDashboard.TryDropStored(owner, point, new[] { record.Id }, epoch); }
        finally { Destroy(canvas.gameObject); }
    }
    internal void Cancel() { if (ended) return; ended = true; Destroy(canvas.gameObject); }
}
