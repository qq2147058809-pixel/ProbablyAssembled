using System;
using PCExpansion.Presentation.Workroom;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using PCExpansion.Logic.Workroom;
using UnityEngine;
using UnityEngine.UI;

namespace PCExpansion;

/// <summary>主板与机箱共用保管槽，各自持有独立非模态装配及材料维修视图。</summary>
internal sealed class WorkroomMachineUi
{
    private sealed class FamilyView
    {
        internal string Family = "";
        internal WorkroomAssemblyWindow Window = null!, RepairWindow = null!;
        internal TextMeshProUGUI Hint = null!, Summary = null!, Status = null!, RepairStatus = null!, Preview = null!;
        internal TextMeshProUGUI? CaseHint;
        internal GameObject Assemble = null!, Disassemble = null!, Return = null!, ExecuteRepair = null!, Viewport = null!, AutoFill = null!, PreviewUp = null!, PreviewDown = null!;
        internal long SummaryEpoch = -1, SummaryRevision = -1;
        internal bool SummaryChinese;
        internal MachineAssemblyRuntime.View? AssemblyView;
        internal readonly List<(string Kind, int Index, WorkroomAssemblySlotUi Ui)> Content = new();
        internal string PreviewText = "";
        internal MachineRepairRuntime.View? DisplaySnapshot;
        internal MachineRepairRuntime.PreviewToken? RepairToken;
        internal float PreviewOffset, PreviewHeight;
    }

    private readonly RoomAudioRuntime audio;
    private readonly WorkroomUiState uiState;
    private readonly MachineAssemblyRuntime assembly;
    private readonly PlacementRuntime placement;
    private readonly List<FamilyView> families = new();
    private readonly List<WorkroomAssemblySlotUi> slots = new();
    private readonly GameObject ghostRoot;
    private readonly Image ghost;
    private long epoch, revision = -1, generation = -1;
    private IEnumerable<WorkroomAssemblyWindow> Windows => families.SelectMany(family => new[] { family.Window, family.RepairWindow });
    internal bool Open => Windows.Any(window => window.Open);
    internal int TopIndex => Windows.Where(window => window.Open)
        .Select(window => window.Root.transform.GetSiblingIndex()).DefaultIfEmpty(-1).Max();
    internal bool Dragging => Windows.Any(window => window.Dragging);
    internal bool Alive => UiElements.Alive(ghostRoot) && Windows.All(window => UiElements.Alive(window.Root));
    private WorkroomAssemblyWindow? TopAt(Vector2 point) => WorkroomWindowTools.TopAt(Windows, point);
    internal int SiblingIndex(Vector2 point) => TopAt(point)?.Root.transform.GetSiblingIndex() ?? -1;
    internal bool OwnsRoot(GameObject root) => Windows.Any(window => window.Root.ReferenceKey() == root.ReferenceKey());

    internal static string FontText => string.Join("", new[] { "motherboard_title", "case_title", "repair_title", "need_body",
        "assembly_hint", "assemble", "disassemble", "repair", "return_all", "repair_execute", "cpu", "cooler", "gpu", "ram", "ssd",
        "motherboard", "case", "psu", "hdd", "fan", "motherboard_body", "case_body", "quick_unavailable" }
        .Select(key => WorkroomMachineAssembly.Text(key, "", 0))) + WorkroomComponentTemplates.Text("auto_fill") + "T12345×↑↓—" + WorkroomAutoFillUi.FontText + WorkroomPickerUi.FontText + WorkroomPanelSkin.FontText;

    internal WorkroomMachineUi(WorkroomUiState uiState, PlacementRuntime placement, MachineAssemblyRuntime assembly, Canvas canvas, Transform reference, TMP_FontAsset font)
    {
        this.uiState = uiState; audio = canvas.GetComponent<WorkroomUiOwner>().Context.Owner.RoomAudio;
        this.placement = placement; this.assembly = assembly;
        families.Add(BuildFamily(canvas, reference, font, WorkroomMachineAssembly.Motherboard, 0));
        families.Add(BuildFamily(canvas, reference, font, WorkroomMachineAssembly.Case, 1));
        ghostRoot = UiElements.New("MachineDragPreview", canvas.transform);
        ghostRoot.SetActive(false);
        ghost = UiElements.Image(ghostRoot.transform, "Icon", Color.white, false);
        ghost.preserveAspect = true;
    }

    private FamilyView BuildFamily(Canvas canvas, Transform reference, TMP_FontAsset font, string family, int offset)
    {
        var view = new FamilyView { Family = family };
        view.Window = new WorkroomAssemblyWindow(uiState, placement, canvas, reference, font, "MachineAssembly_"+family,
            WorkroomMachineAssembly.Text(family+"_title"), 352+offset*16, 64, 720, 424, () => Hide(view.Window));
        view.Hint = Label(view.Window.Root, font, "Hint", 188, 40, 350, 16);
        view.Hint.enableWordWrapping = false; view.Hint.overflowMode = TextOverflowModes.Ellipsis;
        if (family == WorkroomMachineAssembly.Case)
        {
            var strip = WorkroomPanelSkin.Surface(view.Window.Root, "OpenSlotStrip", 188, 62, 380, 24);
            view.CaseHint = Label(strip, font, "Hint", 12, 0, 356, 24);
            view.CaseHint.enableWordWrapping = false; view.CaseHint.overflowMode = TextOverflowModes.Ellipsis;
        }
        AddSlot(canvas, view.Window, font, WorkroomMachineAssembly.MainSlot(family),
            WorkroomMachineAssembly.Text(family+"_body"), 18, 50, 134, 196, true);
        var cell = 0;
        foreach (var kind in WorkroomMachineAssembly.Kinds(family))
        for (var index = 0; index < WorkroomMachineAssembly.MaxCount(family, kind); index++, cell++)
        {
            var name = WorkroomMachineAssembly.Text(kind) + (WorkroomMachineAssembly.MaxCount(family, kind) > 1 ? (index+1).ToString() : "");
            var slot = AddSlot(canvas, view.Window, font, WorkroomMachineAssembly.Slot(family, kind, index), name,
                130+(cell%5)*101, 78+(cell/5)*78, 94, 72);
            PlacePart(slot, family, kind, index);
            view.Content.Add((kind, index, slot));
        }
        var viewport = UiElements.Image(view.Window.Root.transform, "SummaryViewport", Color.clear, true).gameObject;
        UiElements.Place(viewport, 18, 282, 138, 106);
        viewport.AddComponent<RectMask2D>();
        var scroll = viewport.AddComponent<ScrollRect>();
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 18;
        view.Summary = Label(viewport, font, "Summary", 0, 0, 138, 106);
        scroll.viewport = UiElements.Rect(viewport);
        scroll.content = view.Summary.rectTransform;
        view.Summary.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        view.Summary.richText = true;
        view.Summary.alignment = TextAlignmentOptions.TopLeft;
        view.Status = Label(view.Window.Root, font, "Status", 18, 282, 134, 26);
        view.Window.Picker.EnableMissing(596, 6, 68);
        view.AutoFill = new WorkroomAutoFillUi(canvas, view.Window, font, family, true).FillButton;
        view.Assemble = ActionButton(canvas, view.Window.Root, font, "Assemble", "assemble", 366, 396, 80,
            () => ConfirmAssembly(view, false));
        view.Disassemble = ActionButton(canvas, view.Window.Root, font, "Disassemble", "disassemble", 451, 396, 80,
            () => ConfirmAssembly(view, true));
        ActionButton(canvas, view.Window.Root, font, "Repair", "repair", 536, 396, 80,
            () => { WorkroomDriver.OpenRepairPreview(family); view.RepairWindow.Show(); CancelPreview(); Update(false); });
        view.Return = ActionButton(canvas, view.Window.Root, font, "ReturnAll", "return_all", 621, 396, 83,
            () => placement.ReturnSlots(WorkroomMachineAssembly.Slots(family), epoch));
        foreach (var button in new[] { view.Assemble, view.Disassemble, view.Return, view.Window.Root.transform.Find("Repair").gameObject })
        {
            var rect = UiElements.Rect(button);
            UiElements.Place(button, rect.anchoredPosition.x, 392, rect.rect.width, 30);
        }
        WorkroomPanelSkin.Style(view.Assemble, WorkroomPanelSkin.SkinStyle.Primary);

        view.RepairWindow = new WorkroomAssemblyWindow(uiState, placement, canvas, reference, font, "MachineRepair_"+family,
            WorkroomMachineAssembly.Text("repair_title", WorkroomMachineAssembly.Text(family)), 26+offset*24, 64, 720, 424,
            () => Hide(view.RepairWindow));
        AddSlot(canvas, view.RepairWindow, font, WorkroomMachineAssembly.MainSlot(family),
            WorkroomMachineAssembly.Text(family+"_body"), 18, 50, 134, 196, true);
        AddSlot(canvas, view.RepairWindow, font, WorkroomMachineAssembly.MainSlot(family),
            WorkroomMachineAssembly.Text(family+"_body"), 204, 110, 140, 220);
        view.Viewport = UiElements.New("PreviewViewport", view.RepairWindow.Root.transform);
        UiElements.Place(view.Viewport, 360, 88, 332, 262);
        if (view.Viewport.AddComponent<RectMask2D>() == null)
            throw new InvalidOperationException("本体维修预览裁剪组件未就绪。");
        view.Preview = Label(view.Viewport, font, "Preview", 13, 6, WorkroomPanelSkin.PreviewWidth, WorkroomPanelSkin.PreviewHeight);
        view.Preview.alignment = TextAlignmentOptions.TopLeft;
        WorkroomPanelSkin.Label(view.Preview, 16, .7f); view.Preview.richText = true;
        var up = ActionButton(canvas, view.RepairWindow.Root, font, "Previous", "", 360, 356, 160, () => ScrollPreview(view, -90));
        var down = ActionButton(canvas, view.RepairWindow.Root, font, "Next", "", 532, 356, 160, () => ScrollPreview(view, 90));
        view.PreviewUp = up; view.PreviewDown = down;
        up.GetComponentInChildren<TextMeshProUGUI>().text = "↑";
        down.GetComponentInChildren<TextMeshProUGUI>().text = "↓";
        view.ExecuteRepair = ActionButton(canvas, view.RepairWindow.Root, font, "ExecuteRepair", "repair_execute", 176, 396, 528,
            () => view.RepairToken?.Owner.Confirm(view.RepairToken));
        UiElements.Place(view.ExecuteRepair, 176, 392, 528, 30);
        WorkroomPanelSkin.Style(view.ExecuteRepair, WorkroomPanelSkin.SkinStyle.Primary);
        view.RepairWindow.Picker.EnableAutoReturn();
        view.RepairWindow.Picker.EnableRepairSelection();
        view.RepairStatus = Label(view.RepairWindow.Root, font, "Status", 18, 314, 134, 70);
        return view;
    }

    private static void PlacePart(WorkroomAssemblySlotUi ui, string family, string kind, int index)
    {
        if (family == WorkroomMachineAssembly.Motherboard)
        {
            switch (kind)
            {
                case "cpu": ui.Layout(210, 81, 80, 96); break;
                case "cooler": ui.Layout(306, 81, 82, 96); break;
                case "ram": ui.Layout(478+index*51, 68, 46, 148); break;
                case "gpu": ui.Layout(211+index*105, 224, 87, 150); break;
                case "ssd": ui.Layout(493, 262+index*70, 172, 58); break;
            }
        }
        else
        {
            switch (kind)
            {
                case "motherboard": ui.Layout(261, 105, 168, 167); break;
                case "psu": ui.Layout(240, 298, 192, 78); break;
                case "fan": ui.Layout(581, 48+index*84, 88, 80); break;
            }
        }
    }

    private WorkroomAssemblySlotUi AddSlot(Canvas canvas, WorkroomAssemblyWindow parent, TMP_FontAsset font, string slot, string name,
        float x, float y, float width, float height, bool bodyPreview = false)
    {
        var ui = new WorkroomAssemblySlotUi(parent, canvas, parent.Root.transform, font, slot, name, x, y, width, height, bodyPreview);
        slots.Add(ui); return ui;
    }
    private static TextMeshProUGUI Label(GameObject parent, TMP_FontAsset font, string name, float x, float y, float width, float height)
    {
        var label = UiElements.Text(parent.transform, name, "", font, 11, true);
        label.enableWordWrapping = true;
        WorkroomPanelSkin.Label(label, name == "Summary" ? 10.5f : 11, .5f);
        UiElements.Place(label.gameObject, x, y, width, height); return label;
    }
    private static GameObject ActionButton(Canvas canvas, GameObject parent, TMP_FontAsset font, string name, string key,
        float x, float y, float width, Action action)
    {
        var button = WorkroomPanelSkin.Button(canvas, parent.transform, name, key == "" ? "" : WorkroomMachineAssembly.Text(key), font, 12, action);
        UiElements.Place(button, x, y, width, 26); WorkroomPanelSkin.Style(button, WorkroomPanelSkin.SkinStyle.Ghost); return button;
    }
    private static void ScrollPreview(FamilyView view, float delta)
    {
        view.PreviewOffset = Mathf.Clamp(view.PreviewOffset+delta, 0, Math.Max(0, view.PreviewHeight-WorkroomPanelSkin.PreviewHeight));
        UiElements.Place(view.Preview.gameObject, 13, 6-view.PreviewOffset, WorkroomPanelSkin.PreviewWidth, view.PreviewHeight);
    }
    private void Hide(WorkroomAssemblyWindow window)
    {
        var wasOpen = window.Open;
        window.Hide(); assembly.ResetPreviews(); InvalidateAssemblyViews(); CancelPreview();
        if (wasOpen)
        {
            var view = families.First(candidate => ReferenceEquals(candidate.Window, window) || ReferenceEquals(candidate.RepairWindow, window));
            audio.Play(view.Family == WorkroomMachineAssembly.Motherboard ? "motherboard_close" : "case_close");
        }
    }
    internal bool IsOpen(string family) => families.First(view => view.Family == family).Window.Open;
    internal void Show(string family)
    {
        assembly.OpenPreview(); InvalidateAssemblyViews();
        families.First(view => view.Family == family).Window.Show(); CancelPreview(); Update(false);
    }
    internal void ShowStaged(string family, bool repair)
    {
        assembly.OpenPreview(); InvalidateAssemblyViews();
        var view = families.First(candidate => candidate.Family == family);
        if (repair) WorkroomDriver.OpenRepairPreview(family);
        (repair ? view.Window : view.RepairWindow).Hide();
        (repair ? view.RepairWindow : view.Window).Show();
        CancelPreview(); Update(false);
    }
    internal void Close() { foreach (var window in Windows) window.Hide(); assembly.ResetPreviews(); InvalidateAssemblyViews(); CancelPreview(); }
    internal void CloseTop()
    {
        var top = WorkroomWindowTools.TopOpen(Windows);
        if (top != null) Hide(top);
    }
    internal bool Hit(Vector2 point) => TopAt(point) != null;
    internal string? HitSlot(Vector2 point)
    {
        var top = TopAt(point);
        return top == null ? null : slots.FirstOrDefault(slot => slot.Root.transform.parent.ReferenceKey() == top.Root.transform.ReferenceKey() && slot.Hit(point))?.Slot;
    }
    private WorkroomAssemblySlotUi? Compatible(WorkroomAssemblyWindow window, WorkroomItemCodec.Snapshot item) =>
        slots.FirstOrDefault(slot => slot.Root.activeInHierarchy && slot.Root.transform.parent.ReferenceKey() == window.Root.transform.ReferenceKey() &&
            slot.Enabled && uiState.At(slot.Slot) == null &&
            Exposed(slot, window) && WorkroomMachineAssembly.Accepts(slot.Slot, item, uiState.Driver.Storage.State.FindSlot));
    internal string? ResolveBody(Vector2 point, WorkroomItemCodec.Snapshot item)
    {
        var top = TopAt(point);
        return top != null && top.HitBody(point) ? Compatible(top, item)?.Slot : null;
    }
    internal WorkroomStorageState.Record? HoveredItem(Vector2 point)
    {
        var slot = HitSlot(point);
        return slot == null ? null : uiState.At(slot);
    }
    private static Rect ScreenBounds(GameObject root) => WorkroomWindowTools.ScreenBounds(root);
    private static bool Exposed(WorkroomAssemblySlotUi slot, WorkroomAssemblyWindow owner)
    {
        var bounds = ScreenBounds(slot.Root);
        var parent = owner.Root.transform.parent;
        for (var i = owner.Root.transform.GetSiblingIndex()+1; i < parent.childCount; i++)
        {
            var root = parent.GetChild(i).gameObject;
            if (root.activeInHierarchy && root.GetComponent<Image>()?.raycastTarget == true && ScreenBounds(root).Overlaps(bounds)) return false;
        }
        return true;
    }
    internal bool QuickStage(string id, long generation)
    {
        var record = placement.Storage.State.Find(id);
        if (record?.Place != "room" || generation != placement.Storage.State.Epoch) return false;
        // Repair mirrors share a logical slot. Pick one UI on the top window,
        // then submit exactly one existing atomic staging command.
        var top = Windows.Where(window => window.Open)
            .OrderByDescending(window => window.Root.transform.GetSiblingIndex()).FirstOrDefault();
        var target = top == null ? null : Compatible(top, record.Item);
        if (target == null) { uiState.Notice(audio, "quick_unavailable"); return false; }
        return placement.Stage(id, target.Slot, generation, record.Item.Orientation);
    }
    internal void Update(bool allowPress)
    {
        if (!Open) return;
        var top = TopAt(Input.mousePosition);
        foreach (var window in Windows) window.Update(allowPress && ReferenceEquals(window, top));
        epoch = placement.Storage.State.Epoch;
        if (revision != placement.Storage.State.Revision || generation != epoch)
        {
            var names = string.Join("", placement.Storage.State.Items.Where(record => record.Place == "slot").Select(record => record.Item.DisplayName));
            UiFonts.Require((names) + (names)); revision = placement.Storage.State.Revision; generation = epoch;
        }
        var ready = uiState.Ready(epoch);
        foreach (var view in families)
        {
            if (view.Window.Open)
            {
                var tier = uiState.BodyTier(view.Family);
                foreach (var content in view.Content)
                {
                    var active = tier > 0 && content.Index < WorkroomMachineAssembly.Count(view.Family, content.Kind, tier);
                    content.Ui.Root.SetActive(tier > 0); content.Ui.Enabled = active;
                }
                view.Window.Picker.SetMissingEnabled(ready && tier > 0);
                view.Hint.text = tier == 0 ? WorkroomMachineAssembly.Text("need_body", WorkroomMachineAssembly.Text(view.Family+"_body")) :
                    WorkroomMachineAssembly.Text("assembly_hint", tier);
                if (ready && (view.AssemblyView == null || view.SummaryEpoch != epoch ||
                    view.SummaryRevision != placement.Storage.State.Revision || view.SummaryChinese != LanguageText.IsChinese))
                {
                    var display = assembly.Preview(view.Family, epoch);
                    view.AssemblyView = display;
                    if (view.Summary.text != display.Summary)
                    {
                        UiFonts.Require(display.Summary);
                        view.Summary.text = display.Summary;
                        view.Summary.rectTransform.anchoredPosition = Vector2.zero;
                    }
                    view.SummaryEpoch = epoch; view.SummaryRevision = placement.Storage.State.Revision; view.SummaryChinese = LanguageText.IsChinese;
                    if (view.CaseHint != null) view.CaseHint.text = tier == 0 ? "" : WorkroomPanelSkin.Text("open_slots",
                        view.Content.Count(content => content.Ui.Enabled && uiState.At(content.Ui.Slot) == null));
                }
                view.Status.text = view.AssemblyView?.Status ?? "";
                view.RepairStatus.text = "";
                view.Assemble.GetComponent<Button>().interactable = ready && assembly.CanConfirm(view.AssemblyView?.AssembleToken);
                view.Disassemble.GetComponent<Button>().interactable = ready && assembly.CanConfirm(view.AssemblyView?.DisassembleToken);
                view.Return.GetComponent<Button>().interactable = ready && WorkroomMachineAssembly.Slots(view.Family).Any(slot => uiState.At(slot) != null);
                view.AutoFill.GetComponent<Button>().interactable = WorkroomAutoFillUi.CanFill(uiState, view.Family, true, epoch);
            }
            if (!view.RepairWindow.Open) continue;
            var hasTarget = uiState.At(WorkroomMachineAssembly.MainSlot(view.Family)) != null;
            view.Viewport.SetActive(hasTarget); view.PreviewUp.SetActive(hasTarget); view.PreviewDown.SetActive(hasTarget);
            view.RepairToken = null;
            var snapshot = WorkroomDriver.RepairRuntime?.GetPreview(view.Family);
            view.RepairStatus.text = snapshot?.Status ?? WorkroomMachineAssembly.Text("repair_unavailable");
            var preview = ReferenceEquals(snapshot, view.DisplaySnapshot) ? view.PreviewText :
                snapshot?.RichText ?? "";
            view.DisplaySnapshot = snapshot;
            if (preview != view.PreviewText)
            {
                view.PreviewText = preview; view.PreviewOffset = 0;
                UiFonts.Require((preview) + (preview)); view.Preview.text = preview;
                view.PreviewHeight = Math.Max(WorkroomPanelSkin.PreviewHeight, view.Preview.GetPreferredValues(preview, WorkroomPanelSkin.PreviewWidth, float.PositiveInfinity).y);
                ScrollPreview(view, 0);
            }
            view.RepairToken = snapshot?.Token;
            view.ExecuteRepair.GetComponent<Button>().interactable = ready && snapshot?.Allowed == true;
            if (allowPress && ReferenceEquals(top, view.RepairWindow) && !Dragging &&
                RectTransformUtility.RectangleContainsScreenPoint(UiElements.Rect(view.Viewport), Input.mousePosition, null) && Input.mouseScrollDelta.y != 0)
                ScrollPreview(view, -Input.mouseScrollDelta.y*30);
        }
        foreach (var slot in slots) if (slot.Root.activeInHierarchy) slot.Refresh();
        if (allowPress && !Dragging && Input.GetMouseButtonDown(1) && top != null)
            slots.FirstOrDefault(slot => slot.Root.transform.parent.ReferenceKey() == top.Root.transform.ReferenceKey() &&
                slot.Hit(Input.mousePosition) && Exposed(slot, top))?.ReturnOnRightClick();
    }

    private void InvalidateAssemblyViews()
    {
        foreach (var view in families) { view.AssemblyView = null; view.SummaryRevision = -1; }
    }
    private void ConfirmAssembly(FamilyView view, bool disassemble)
    {
        var display = view.AssemblyView;
        assembly.Confirm(disassemble ? display?.DisassembleToken : display?.AssembleToken);
        InvalidateAssemblyViews();
    }

    internal void CancelPreview() { if (UiElements.Alive(ghostRoot)) ghostRoot.SetActive(false); }
    internal void RoomPreview(Sprite? sprite, Vector2 position, Vector2 size, Color color, int orientation, bool flipped, bool visible)
    {
        if (!Open || !visible || !UiElements.Alive(sprite)) { CancelPreview(); return; }
        WorkroomWindowTools.ShowPreview(ghostRoot, ghost, sprite, position, size, color, orientation, flipped);
    }
}
