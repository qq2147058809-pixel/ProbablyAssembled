using System;
using PCExpansion.Presentation.Workroom;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Workroom;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PCExpansion;

/// <summary>独立装配窗口共用拖动和槽位表现；窗口外不接管输入。</summary>
internal sealed class WorkroomAssemblyWindow
{
    internal readonly GameObject Root;
    internal readonly WorkroomPickerUi Picker;
    internal readonly PlacementRuntime Placement;
    internal readonly WorkroomUiState UiState;
    private WorkroomUiState uiState => UiState;
    private readonly GameObject header, close;
    private readonly List<WorkroomAssemblyWindow>? visibleStack;
    private Vector2 pressed, start;
    internal bool Dragging { get; private set; }
    internal bool Open => OwnedUiCleanup.IsAlive(Root) && Root.activeSelf;
    internal static void Focus(WorkroomUiState uiState, GameObject root)
    {
        if (OwnedUiCleanup.IsAlive(uiState.FocusedRoot) && uiState.FocusedRoot!.ReferenceKey() == root.ReferenceKey()) return;
        uiState.FocusedRoot = root; uiState.InteractionVersion++;
    }

    internal WorkroomAssemblyWindow(WorkroomUiState uiState, PlacementRuntime placement, Canvas canvas, Transform parent, TMP_FontAsset font, string name,
        string title, float x, float y, float width, float height, Action onClose, List<WorkroomAssemblyWindow>? visibleStack = null)
    {
        UiState = uiState; Placement = placement;
        this.visibleStack = visibleStack;
        Root = UiElements.Image(parent, name, new Color(.08f,.12f,.13f,1), true).gameObject;
        UiElements.Place(Root, x, y, width, height);
        var theme = name.Contains("motherboard") ? "motherboard" : name.Contains("case") ? "case" : "component";
        WorkroomPanelSkin.Scene(Root, theme);
        Root.GetComponent<Image>().color = new Color(.110f,.149f,.133f,1);
        header = UiElements.Image(Root.transform, "Header", new Color(.133f,.188f,.165f,1), true).gameObject;
        UiSurfaceAssets.Fill(header.GetComponent<Image>(), RenderingGeometry.WindowRadius, RenderingGeometry.Corners.Top);
        UiElements.Place(header, 0, 0, width, 36);
        var label = UiElements.Text(header.transform, "Title", title, font, 18, true);
        UiElements.Place(label.gameObject, 12, 0, width-64, 36);
        WorkroomPanelSkin.Label(label, 17, 1, true);
        label.overflowMode = TextOverflowModes.Ellipsis;
        close = WorkroomPanelSkin.Button(canvas, header.transform, "Close", "Esc", font, 14, onClose, playClickSound: false);
        UiElements.Place(close, width-46, 4, 38, 28);
        WorkroomPanelSkin.Style(close, WorkroomPanelSkin.SkinStyle.Ghost);
        Root.transform.Find("RoundedFrame").SetAsLastSibling();
        var footer = UiElements.Text(Root.transform, "WindowHint", WorkroomComponentTemplates.Text("window_hint"), font, 10);
        if (name.StartsWith("MachineAssembly_", StringComparison.Ordinal))
            UiElements.Place(footer.gameObject, 274, 4, 310, 27);
        else
            UiElements.Place(footer.gameObject, 12, height-30, 150, 28);
        footer.enableWordWrapping = true;
        footer.fontSize = 9;
        footer.overflowMode = TextOverflowModes.Truncate;
        Picker = new WorkroomPickerUi(canvas, this, font);
        Root.SetActive(false);
    }

    internal bool Hit(Vector2 point) => Open && RectTransformUtility.RectangleContainsScreenPoint(UiElements.Rect(Root), point, null);
    internal void Show()
    {
        if (!OwnedUiCleanup.IsAlive(Root)) return;
        uiState.InteractionVersion++; Focus(uiState, Root);
        if (!Open)
        {
            uiState.Pickers.Add(Picker);
            uiState.SlotLayoutVersion++;
        }
        Root.SetActive(true);
        BringToFront();
    }
    internal void BringToFront()
    {
        Root.transform.SetAsLastSibling();
        if (visibleStack == null) return;
        visibleStack.Remove(this);
        visibleStack.Add(this);
    }

    internal void Hide()
    {
        var wasOpen = Open;
        if (wasOpen) uiState.InteractionVersion++;
        visibleStack?.Remove(this);
        if (uiState.Pickers.Remove(Picker)) uiState.SlotLayoutVersion++;
        if (ReferenceEquals(uiState.DraggedWindow, this)) uiState.DraggedWindow = null;
        WorkroomAutoFillUi.CloseFor(uiState, this);
        WorkroomPickerUi.CloseFor(uiState, this);
        Dragging = false; uiState.PreviewSlot = null;
        OwnedUiCleanup.Deactivate(Root);
        if (wasOpen) uiState.Driver.DismissOperationNotice();
    }
    private bool HeaderButtonAt(Vector2 point)
    {
        foreach (var button in Root.GetComponentsInChildren<Button>())
            if (button.gameObject.activeInHierarchy && RectTransformUtility.RectangleContainsScreenPoint(
                UiElements.Rect(button.gameObject), point, null)) return true;
        return false;
    }
    internal bool HitBody(Vector2 point)
    {
        if (!Hit(point) || RectTransformUtility.RectangleContainsScreenPoint(UiElements.Rect(header), point, null)) return false;
        for (var i = 0; i < Root.transform.childCount; i++)
        {
            var child = Root.transform.GetChild(i).gameObject;
            if (child.activeInHierarchy && child.GetComponent<Button>() != null &&
                RectTransformUtility.RectangleContainsScreenPoint(UiElements.Rect(child), point, null)) return false;
        }
        return true;
    }
    internal void Update(bool allowPress)
    {
        if (!Open) return;
        var parent = Root.transform.parent.As<RectTransform>();
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, Input.mousePosition, null, out var point)) return;
        var rect = UiElements.Rect(Root);
        if (allowPress && !WorkroomAutoFillUi.OwnsInput(uiState) && !WorkroomPickerUi.OwnsInput(uiState) && Input.GetMouseButtonDown(0) && Hit(Input.mousePosition))
        {
            Focus(uiState, Root);
            BringToFront();
            if (RectTransformUtility.RectangleContainsScreenPoint(UiElements.Rect(header), Input.mousePosition, null) &&
                !HeaderButtonAt(Input.mousePosition))
            { Dragging = true; uiState.DraggedWindow = this; pressed = point; start = rect.anchoredPosition; uiState.InteractionVersion++; }
        }
        if (Dragging && Input.GetMouseButton(0)) rect.anchoredPosition = start + point-pressed;
        if (Dragging && !Input.GetMouseButton(0))
        {
            Dragging = false;
            if (ReferenceEquals(uiState.DraggedWindow, this)) uiState.DraggedWindow = null;
        }
        var position = rect.anchoredPosition;
        var clamped = WorkroomViewLayout.ClampWindow(position.x, position.y, rect.rect.width, rect.rect.height);
        position.x = clamped.X; position.y = clamped.Y;
        rect.anchoredPosition = position;
    }
}

internal sealed class WorkroomAssemblySlotUi
{
    internal readonly string Slot;
    internal bool RouteBody, Enabled = true;
    internal string Target => RouteBody ? WorkroomComponentAssembly.EntryBoard : Slot;
    internal string EmptyName => empty;
    internal bool IsBody => bodyPreview || Slot == WorkroomComponentAssembly.EntryBoard || Slot.EndsWith(".body", StringComparison.Ordinal) || Slot.Contains(".body.");
    internal readonly GameObject Root;
    private readonly Button button;
    private readonly Image icon;
    private readonly TextMeshProUGUI label, condition;
    private readonly TextMeshProUGUI emptyMark;
    private readonly GameObject picture;
    private readonly bool bodyPreview;
    private readonly string empty;
    private readonly PlacementRuntime placement;
    private readonly WorkroomUiState uiState;
    private readonly WorkroomAssemblyWindow window;
    private WorkroomItemCodec.Snapshot? displayed;
    private string? displayedLocale;
    private static void ResetClicks(WorkroomUiState uiState) { uiState.ClickedSlot = null; uiState.ClickedId = null; }
    private static void SamplePress(WorkroomUiState uiState)
    {
        // Track the current gesture independently of an earlier click. Unity's
        // Button may still click after an out-and-back move without a drag handler.
        // Keep release evidence through this frame for either callback/render order.
        var down = Input.GetMouseButtonDown(0);
        if (down && uiState.PressFrame != Time.frameCount)
        {
            uiState.PressFrame = Time.frameCount; uiState.PressTracked = true; uiState.PressMoved = false;
            uiState.PressPosition = Input.mousePosition;
        }
        if (!uiState.PressTracked) return;
        if (!down && !Input.GetMouseButton(0) && !Input.GetMouseButtonUp(0))
        { uiState.PressTracked = uiState.PressMoved = false; return; }
        if (((Vector2)Input.mousePosition-uiState.PressPosition).sqrMagnitude > 16) uiState.PressMoved = true;
    }
    internal static void SamplePointer(WorkroomUiState uiState)
    {
        SamplePress(uiState);
        if (uiState.ClickedSlot == null) return;
        if (!OwnedUiCleanup.IsAlive(uiState.ClickedSlot.Root) || !uiState.ClickedSlot.Root.activeInHierarchy ||
            WorkroomAutoFillUi.OwnsInput(uiState) || WorkroomPickerUi.OwnsInput(uiState) ||
            uiState.ClickEpoch != uiState.ClickedSlot.placement.Storage.State.Epoch || uiState.ClickRevision != uiState.ClickedSlot.placement.Storage.State.Revision ||
            uiState.ClickInteraction != uiState.InteractionVersion ||
            (global::ItemMouseDragHandler.current?.Native().isDragging ?? false) ||
            Input.GetMouseButtonDown(0) && !uiState.ClickedSlot.Hit(Input.mousePosition) ||
            Input.GetMouseButtonDown(1) || Input.GetKeyDown(KeyCode.Escape) ||
            (Input.GetMouseButton(0) && ((Vector2)Input.mousePosition-uiState.ClickedPosition).sqrMagnitude > 16)) ResetClicks(uiState);
    }
    private void Click()
    {
        SamplePress(uiState);
        if (uiState.PressTracked && uiState.PressMoved) { ResetClicks(uiState); return; }
        if (!Enabled || Epoch != placement.Storage.State.Epoch || !uiState.Ready(Epoch) ||
            WorkroomAutoFillUi.OwnsInput(uiState) || WorkroomPickerUi.OwnsInput(uiState) ||
            (global::ItemMouseDragHandler.current?.Native().isDragging ?? false)) { ResetClicks(uiState); return; }
        var record = uiState.At(Slot);
        if (record == null)
        {
            ResetClicks(uiState);
            window.Picker.ShowSlot(this);
            return;
        }
        var threshold = global::ItemMouseDoubleClickHandler.current?.doubleclickTimeThresholdSeconds ?? .3f;
        if (!float.IsFinite(threshold) || threshold <= 0) threshold = .3f;
        var now = Time.unscaledTime;
        if (ReferenceEquals(uiState.ClickedSlot, this) && uiState.ClickedId == record.Id && uiState.ClickEpoch == Epoch &&
            uiState.ClickRevision == placement.Storage.State.Revision && uiState.ClickInteraction == uiState.InteractionVersion &&
            now >= uiState.ClickedAt && now-uiState.ClickedAt <= threshold && ((Vector2)Input.mousePosition-uiState.ClickedPosition).sqrMagnitude <= 16)
        {
            ResetClicks(uiState);
            placement.ReturnSlots(new[] { Slot }, Epoch);
            return;
        }
        uiState.ClickedSlot = this; uiState.ClickedId = record.Id; uiState.ClickEpoch = Epoch;
        uiState.ClickRevision = placement.Storage.State.Revision; uiState.ClickInteraction = uiState.InteractionVersion;
        uiState.ClickedAt = now; uiState.ClickedPosition = Input.mousePosition;
    }
    internal void ReturnOnRightClick()
    {
        ResetClicks(uiState);
        if (!Input.GetMouseButtonDown(1) || Input.GetMouseButton(0) || !Enabled || !Root.activeInHierarchy ||
            Epoch != placement.Storage.State.Epoch || !uiState.Ready(Epoch) ||
            WorkroomAutoFillUi.OwnsInput(uiState) || WorkroomPickerUi.OwnsInput(uiState) ||
            (global::ItemMouseDragHandler.current?.Native().isDragging ?? false) || uiState.At(Slot) == null) return;
        placement.ReturnSlots(new[] { Slot }, Epoch);
    }
    internal long Epoch;
    internal WorkroomAssemblySlotUi(WorkroomAssemblyWindow window, Canvas canvas, Transform parent, TMP_FontAsset font, string slot,
        string empty, float x, float y, float width, float height, bool bodyPreview = false)
    {
        this.window = window; uiState = window.UiState; placement = window.Placement;
        Slot = slot; this.empty = empty; this.bodyPreview = bodyPreview;
        Root = WorkroomPanelSkin.Button(canvas, parent, slot, "", font, 10, Click, true);
        button = Root.GetComponent<Button>();
        UiElements.Place(Root, x, y, width, height);
        picture = UiElements.New("Picture", Root.transform);
        icon = UiElements.Image(picture.transform, "Icon", Color.white, false); icon.preserveAspect = true;
        icon.gameObject.SetActive(false);
        label = UiElements.Text(Root.transform, "Part", empty, font, 10);
        label.overflowMode = TextOverflowModes.Ellipsis;
        label.enableWordWrapping = bodyPreview;
        condition = UiElements.Text(Root.transform, "Condition", "", font, 10);
        emptyMark = UiElements.Text(Root.transform, "EmptyMark", "+", font, 24);
        Layout(x, y, width, height);
        window.Picker.Register(this);
    }
    internal void Layout(float x, float y, float width, float height)
    {
        UiElements.Place(Root, x, y, width, height);
        UiElements.Place(picture, 6, bodyPreview ? 6 : 21, width-12, Math.Max(14, height-(bodyPreview ? 62 : 40)));
        UiElements.Place(label.gameObject, 3, bodyPreview ? height-53 : 1, width-6, bodyPreview ? 36 : 18);
        UiElements.Place(condition.gameObject, 3, height-16, width-6, 15);
        UiElements.Place(emptyMark.gameObject, 6, 20, width-12, Math.Max(20,height-40));
        if (displayed != null) WorkroomItemSprite.Pose(icon, displayed.Orientation, displayed.Flipped, UiElements.Rect(picture).rect.size);
    }
    internal bool Hit(Vector2 point) => Root.activeInHierarchy &&
        RectTransformUtility.RectangleContainsScreenPoint(UiElements.Rect(Root), point, null);
    internal bool Refresh(bool ready)
    {
        Epoch = placement.Storage.State.Epoch;
        var record = uiState.At(Slot);
        if (!ReferenceEquals(displayed, record?.Item) || displayedLocale != LanguageText.LocaleCode || record != null && !UiElements.Alive(icon.sprite))
        {
            displayed = record?.Item; displayedLocale = LanguageText.LocaleCode;
            icon.sprite = record == null ? null : WorkroomInventoryUi.Icon(record.Item);
            icon.gameObject.SetActive(record != null && UiElements.Alive(icon.sprite));
            if (record != null)
            {
                var size = UiElements.Rect(icon.transform.parent.gameObject).rect.size;
                WorkroomItemSprite.Pose(icon, record.Item.Orientation, record.Item.Flipped, size);
            }
            label.text = bodyPreview ? record?.Item.DisplayName ?? empty : empty;
            var tier = record == null ? 0 : ComponentCatalog.Find(record.Item.Identifier)?.Tier ?? 0;
            condition.text = record == null ? "" : (bodyPreview && tier > 0 ? "T"+tier+" · " : "") +
                WorkroomComponentTemplates.Text(record.Item.Broken ? "broken_short" : "intact_short");
            if (record != null && WorkroomComponentTemplates.TryPart(record.Item.Identifier, out var partFamily, out var partKind, out var partTier) &&
                partFamily.Key == "psu" && partKind == "power")
                condition.text = WorkroomComponentTemplates.PsuWatts(partTier) + "W · " + condition.text;
            condition.color = record?.Item.Broken == true ? WorkroomPanelSkin.Rust : WorkroomPanelSkin.Teal;
        }
        emptyMark.gameObject.SetActive(record == null);
        button.interactable = Enabled && ready;
        WorkroomPanelSkin.Opacity(Root, button.interactable ? 1 : .4f);
        emptyMark.color = new Color(.933f,.918f,.867f,.35f);
        WorkroomPanelSkin.Selected(Root, uiState.PreviewSlot == Target);
        return record == null || UiElements.Alive(icon.sprite);
    }
}

/// <summary>一个可见工作台复用处理和六类装配布局；物品切换先由保管模型提交。</summary>
