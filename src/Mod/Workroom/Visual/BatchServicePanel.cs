using PCExpansion.Presentation.Workroom;
using UnityEngine;

namespace PCExpansion;

// Only the picker is modal. Between selections the native machinery window
// receives normal inventory drag/drop, including the battery and module bay.
internal sealed class BatchServicePanel
{
    private readonly WorkroomDriver driver;
    private readonly GameObject layer;
    private readonly WorkroomAssemblyWindow window;
    private BatchServiceDashboard? dashboard;
    private ProductionCycleDashboard? production;
    private object? displaySession;
    private bool Bound => displaySession != null && ReferenceEquals(displaySession, dashboard?.DisplaySession ?? production?.DisplaySession);
    private bool placeOnOpen, dragging;
    private Vector2 dragOffset;
    internal bool Visible => (dashboard != null || production != null) && window.Open;
    internal BatchServicePanel(WorkroomDriver driver, Canvas canvas, GameObject reference)
    {
        this.driver = driver;
        var title = LanguageText.Get("production.service.picker");
        var font = UiFonts.Require(title);
        layer = UiElements.New("BatchServicePickerLayer", reference.transform);
        UiElements.Stretch(layer);
        window = new WorkroomAssemblyWindow(driver.UiState, driver.Placement, canvas, layer.transform, font,
            "BatchServicePicker", title, 0, 0, 1280, 720, Close);
        // The shared picker draws its own popup and source controls. Its host
        // supplies positioning only; no assembly mat is shown underneath.
        window.Root.GetComponent<UnityEngine.UI.Image>().enabled = false;
        for (var i = 0; i < window.Root.transform.childCount; i++)
            window.Root.transform.GetChild(i).gameObject.SetActive(false);
        layer.SetActive(false);
    }
    internal void Show(BatchServiceDashboard source)
    {
        if (source.Current && source.DisplaySession is { } session) ShowPicker(source, null, session);
    }
    internal void Show(ProductionCycleDashboard source)
    {
        if (source.Current && source.DisplaySession is { } session) ShowPicker(null, source, session);
    }
    private void ShowPicker(BatchServiceDashboard? batch, ProductionCycleDashboard? cycle, object session)
    {
        WorkroomPickerUi.CloseActive(driver.UiState);
        WorkroomAutoFillUi.CloseActive(driver.UiState);
        dashboard = batch; production = cycle; displaySession = session;
        placeOnOpen = true; dragging = false;
        layer.SetActive(true); layer.transform.SetAsLastSibling();
        window.Show(); window.Picker.ShowService(this);
    }
    internal void Close()
    {
        dashboard = null; production = null; displaySession = null;
        dragging = false;
        window.Hide();
        OwnedUiCleanup.Deactivate(layer);
    }
    internal bool Scanning => production?.Scanner == true;
    internal int ScanQuality => Scanning && Bound ? production!.DisplayedQuality : 0;
    internal bool ListsSample(PlacementCandidate candidate) => Bound && production?.ListsCandidate(candidate) == true;
    internal bool BoxOnly => production != null;
    internal int IngotCount => Bound ? production?.IngotCount ?? 0 : 0;
    internal bool Melting => Bound && production?.BulkMelting == true;
    internal bool Confirm() => Bound && (production?.ConfirmPicker() ?? true);
    internal bool Contains(PlacementCandidate candidate) => Bound && (dashboard?.Contains(candidate) ?? production!.Contains(candidate));
    internal int Priority(PlacementCandidate candidate, string reason)
    {
        if (!Bound) return int.MaxValue;
        if (dashboard != null) return dashboard.Priority(candidate);
        return reason.Length == 0 ? 0 : 1;
    }
    internal string Reason(PlacementCandidate candidate) => Bound ? dashboard?.Reason(candidate) ?? production!.Reason(candidate) : LanguageText.Get("production.service.unavailable");
    internal void Toggle(PlacementCandidate candidate)
    {
        if (!Bound) return;
        if (dashboard != null) dashboard.Toggle(candidate); else production!.Toggle(candidate);
    }
    internal void Update()
    {
        if (!Bound || driver.UiState.ActivePicker != window.Picker)
        {
            Close();
            return;
        }
        UpdatePopupPosition();
    }
    private void UpdatePopupPosition()
    {
        var popup = window.Picker.ServicePopupRect;
        if (popup == null) return;
        var parent = (RectTransform)popup.parent;
        if (placeOnOpen)
        {
            // The native shop window can live on a letterbox camera. Project its
            // edges to the same overlay used by the fitted workroom picker.
            var machine = (dashboard?.Machine ?? production!.Machine).contentWindow;
            var root = machine.rectTransform;
            var canvas = root.GetComponentInParent<Canvas>().rootCanvas;
            var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            var corner = new Vector3(root.rect.xMin, root.rect.yMax);
            var left = RectTransformUtility.WorldToScreenPoint(camera, root.TransformPoint(corner));
            var right = RectTransformUtility.WorldToScreenPoint(camera,
                root.TransformPoint(corner + Vector3.right * machine.widthPixels));
            var localLeft = LocalPoint(parent, left);
            var localRight = LocalPoint(parent, right);
            var position = WorkroomViewLayout.PlacePickerBeside(localLeft.x, localRight.x, localLeft.y,
                popup.rect.width, popup.rect.height);
            popup.anchoredPosition = new Vector2(position.X, position.Y);
            placeOnOpen = false;
        }
        if (Input.GetMouseButtonDown(0))
        {
            var hit = UiPointer.Target();
            var header = window.Picker.ServiceTitleBarRect;
            dragging = header != null && hit != null && hit.transform.IsChildOf(header);
            if (dragging) dragOffset = popup.anchoredPosition - LocalPoint(parent, Input.mousePosition);
        }
        if (!Input.GetMouseButton(0)) dragging = false;
        if (dragging)
        {
            var point = LocalPoint(parent, Input.mousePosition) + dragOffset;
            var position = WorkroomViewLayout.ClampWindow(point.x, point.y, popup.rect.width, popup.rect.height);
            popup.anchoredPosition = new Vector2(position.X, position.Y);
        }
    }
    private static Vector2 LocalPoint(RectTransform parent, Vector2 screen)
    {
        RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screen, null, out var point);
        return point - new Vector2(parent.rect.xMin, parent.rect.yMax);
    }
}
