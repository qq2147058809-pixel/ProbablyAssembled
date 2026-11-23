using System;
using PCExpansion.Presentation.Workroom;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Workroom;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PCExpansion;

internal sealed class WorkroomComponentUi
{
    private readonly RoomAudioRuntime audio;
    private readonly WorkroomUiState uiState;
    private readonly PartProcessingRuntime processing;
    private readonly PlacementRuntime placement;
    private readonly ComponentAssemblyRuntime assembly;
    internal readonly WorkroomRecyclingUi Recycling;
    private sealed class FamilyView
    {
        internal WorkroomComponentTemplates.Template Template = null!;
        internal WorkroomAssemblyWindow Window = null!;
        internal TextMeshProUGUI Hint = null!, Summary = null!, Status = null!;
        internal GameObject EmptyStrip = null!;
        internal GameObject Assemble = null!, Return = null!, AutoFill = null!;
        internal long SummaryEpoch = -1, SummaryRevision = -1;
        internal string SummaryLocale = "";
        internal ComponentAssemblyRuntime.View? Preview;
        internal readonly List<(string Kind, int Index, WorkroomAssemblySlotUi Ui)> Content = new();
    }
    private readonly WorkroomAssemblyWindow entry, disassemblyWindow;
    private readonly List<FamilyView> families = new();
    private readonly List<WorkroomAssemblySlotUi> slots = new();
    private readonly TextMeshProUGUI entryStatus, disassemblyStatus, processingPreview;
    private readonly GameObject execute, take, previewViewport, previewUp, previewDown, discardWarning;
    private readonly Dictionary<WorkroomAssemblyWindow, (GameObject Processing, GameObject Assembly)> workbenchModes = new();
    private WorkroomAssemblyWindow? activeWindow;
    private FamilyView? selectedFamily;
    private bool assemblyMode;
    private long workbenchEpoch = -1;
    private const float ProcessingWidth = 478, ProcessingHeight = 218;
    private readonly Dictionary<PartProcessingMode, GameObject> modeButtons = new();
    private PartProcessingMode mode;
    private PartProcessingRuntime.DiscardConfirmation? discardConfirmation;
    private string previewText = "";
    private PartProcessingRuntime.View? displaySnapshot;
    private ComponentAssemblyRuntime.View? splitPreview;
    private long splitEpoch = -1, splitRevision = -1;
    private string splitLocale = "";
    private string displayText = "", displayStatus = "";
    private float previewOffset, previewHeight;
    private readonly GameObject ghostRoot;
    private readonly Image ghost;
    private long epoch, revision = -1, generation = -1;
    private IEnumerable<WorkroomAssemblyWindow> Windows => new[] { entry, disassemblyWindow }.Concat(families.Select(family => family.Window));
    internal bool Open => Windows.Any(window => window.Open);
    internal int TopIndex => Windows.Where(window => window.Open)
        .Select(window => window.Root.transform.GetSiblingIndex()).DefaultIfEmpty(-1).Max();
    internal bool Dragging => Windows.Any(window => window.Dragging);
    private WorkroomAssemblyWindow? TopAt(Vector2 point) => WorkroomWindowTools.TopAt(Windows, point);
    internal int SiblingIndex(Vector2 point) => TopAt(point)?.Root.transform.GetSiblingIndex() ?? -1;

    internal static string FontText => string.Join("", new[] { "entry_title", "processing_title", "workbench_processing", "workbench_assembly", "entry_hint", "assembly_hint", "assembly_title",
        "assembly_summary", "assemble", "mode_disassemble", "mode_repair", "mode_recycle", "mode_discard", "discard_confirm", "open", "resume", "return_all", "take",
        "window_hint", "need_body", "processing_target", "intact_short", "broken_short", "quick_unavailable",
        "capacity_summary", "capacity_vram", "capacity_ram", "capacity_storage", "auto_fill",
        "assembly_body_hint", "assembly_actual_summary", "recycle_quantity", "recycle_quantity_edit", "recycle_quantity_hint",
        "processing_cash_recovery", "processing_invalid_quantity", "processing_missing_quantity", "processing_cash_limit",
        "processing_missing_cash", "processing_cash_header", "processing_cash_ready", "processing_recycle_batch_header",
        "processing_recycle_quantity_needed", "processing_recycle_quantity_estimate",
        "processing_recycle_quantity_zero", "processing_recycle_quantity_limit",
        "capacity_health_summary", "rotor_integrated", "power_integrated", "power_part_name", "power_part_description",
        "power_health_summary", "assembly_power_hint", "assembly_power_summary" }
        .Select(key => WorkroomComponentTemplates.Text(key, "", 0, 0, 0, 0, 0))) +
        string.Join("", WorkroomComponentTemplates.All.Select(template => template.Name + string.Join("", template.Kinds.Select(template.PartName)))) + "T0123456789×↑↓—−+_【】GBTB" + WorkroomAutoFillUi.FontText + WorkroomPickerUi.FontText + WorkroomPanelSkin.FontText;

    internal WorkroomComponentUi(WorkroomUiState uiState, PlacementRuntime placement, PartProcessingRuntime processing, BatchRecyclingRuntime recycling, ComponentAssemblyRuntime assembly, Canvas canvas, Transform reference, TMP_FontAsset font)
    {
        this.uiState = uiState; audio = canvas.GetComponent<WorkroomUiOwner>().Context.Owner.RoomAudio;
        this.placement = placement; this.processing = processing; this.assembly = assembly;
        disassemblyWindow = new WorkroomAssemblyWindow(uiState, placement, canvas, reference, font, "ProcessingEntry",
            WorkroomComponentTemplates.Text("entry_title"), 280, 64, 720, 424, () => Hide(disassemblyWindow));
        entry = new WorkroomAssemblyWindow(uiState, placement, canvas, reference, font, "BoardEntry",
            WorkroomComponentTemplates.Text("entry_title"), 280, 64, 720, 424, () => Hide(entry));
        AddSlot(canvas, entry, font, WorkroomComponentAssembly.EntryBoard, WorkroomComponentTemplates.Text("need_body"), 18, 50, 134, 196, true).RouteBody = true;
        entryStatus = Result(entry.Root, font, 18, 284, 134, 98);
        for (var i = 0; i < WorkroomComponentTemplates.All.Count; i++)
        {
            var template = WorkroomComponentTemplates.All[i];
            var family = BuildFamily(canvas, reference, font, template);
            families.Add(family);
        }
        foreach (var window in Windows) BuildWorkbenchModes(canvas, font, window);
        Recycling = new WorkroomRecyclingUi(recycling, canvas, disassemblyWindow, font);
        disassemblyWindow.Picker.EnableRecycling(() => mode == PartProcessingMode.Recycle);
        foreach (var candidate in Enum.GetValues(typeof(PartProcessingMode)).Cast<PartProcessingMode>())
        {
            var current = candidate;
            var button = ActionButton(canvas, disassemblyWindow.Root, font, "Mode_"+current, ModeKey(current),
                188+modeButtons.Count*128, 82, 122, () =>
                {
                    CancelDiscard();
                    if (mode != current) Recycling.Close();
                    mode = current;
                    InvalidateAssemblyViews(mode == PartProcessingMode.Disassemble);
                    if (mode == PartProcessingMode.Recycle || mode == PartProcessingMode.Disassemble) processing.ResetPreviews();
                    else processing.OpenPreview(mode);
                    previewText = ""; previewOffset = 0; Update(false);
                });
            modeButtons.Add(current, button);
            UiElements.Place(button, 188+(modeButtons.Count-1)*128, 82, 122, 30);
            WorkroomPanelSkin.Style(button, current == PartProcessingMode.Discard ? WorkroomPanelSkin.SkinStyle.Danger : WorkroomPanelSkin.SkinStyle.Ghost, true);
        }
        AddSlot(canvas, disassemblyWindow, font, WorkroomComponentAssembly.Disassembly,
            WorkroomComponentTemplates.Text("processing_target"), 18, 50, 134, 196, true);
        disassemblyWindow.Picker.EnableAutoReturn();
        previewViewport = UiElements.New("PreviewViewport", disassemblyWindow.Root.transform);
        UiElements.Place(previewViewport, 188, 120, 504, 230);
        if (previewViewport.AddComponent<RectMask2D>() == null)
            throw new InvalidOperationException("配件处理预览裁剪组件未就绪。");
        processingPreview = UiElements.Text(previewViewport.transform, "Preview", "", font, 11, true);
        processingPreview.enableWordWrapping = true;
        processingPreview.richText = true; WorkroomPanelSkin.Label(processingPreview, 16, .7f);
        processingPreview.alignment = TextAlignmentOptions.TopLeft;
        UiElements.Place(processingPreview.gameObject, 13, 6, ProcessingWidth, ProcessingHeight);
        discardWarning = WorkroomPanelSkin.Panel(processingPreview.gameObject, "DiscardWarning", 0, 0, ProcessingWidth, 70,
            new Color(.878f,.627f,.486f,.08f), 6);
        discardWarning.GetComponent<Image>().color = new Color(.878f,.627f,.486f,.08f);
        discardWarning.transform.Find("RoundedFrame").GetComponent<Image>().color = new Color(.878f,.627f,.486f,.5f);
        var warning = UiElements.Text(discardWarning.transform, "Warning", WorkroomPanelSkin.Text("discard_warning"), font, 16, true);
        UiElements.Place(warning.gameObject, 10, 6, ProcessingWidth-20, 58); warning.enableWordWrapping = true;
        WorkroomPanelSkin.Label(warning, 16); warning.color = WorkroomPanelSkin.Rust; discardWarning.SetActive(false);
        previewUp = ActionButton(canvas, disassemblyWindow.Root, font, "Previous", "", 188, 356, 250, () => ScrollPreview(-90));
        previewDown = ActionButton(canvas, disassemblyWindow.Root, font, "Next", "", 444, 356, 248, () => ScrollPreview(90));
        previewUp.GetComponentInChildren<TextMeshProUGUI>().text = "↑";
        previewDown.GetComponentInChildren<TextMeshProUGUI>().text = "↓";
        execute = ActionButton(canvas, disassemblyWindow.Root, font, "Execute", ModeKey(mode), 188, 396, 250,
            ExecuteProcessing);
        take = ActionButton(canvas, disassemblyWindow.Root, font, "Take", "take", 444, 396, 248,
            () => { CancelDiscard(); placement.ReturnSlots(new[] { WorkroomComponentAssembly.Disassembly }, epoch); });
        UiElements.Place(execute, 188, 390, 250, 30); UiElements.Place(take, 444, 390, 248, 30);
        WorkroomPanelSkin.Style(execute, WorkroomPanelSkin.SkinStyle.Primary);
        disassemblyStatus = Result(disassemblyWindow.Root, font, 18, 318, 134, 66);
        ghostRoot = UiElements.New("AssemblyDragPreview", canvas.transform); ghostRoot.SetActive(false);
        ghost = UiElements.Image(ghostRoot.transform, "Icon", Color.white, false); ghost.preserveAspect = true;
    }

    private FamilyView BuildFamily(Canvas canvas, Transform reference, TMP_FontAsset font, WorkroomComponentTemplates.Template template)
    {
        var family = new FamilyView { Template = template };
        family.Window = new WorkroomAssemblyWindow(uiState, placement, canvas, reference, font, "Assembly_"+template.Key,
            WorkroomComponentTemplates.Text("entry_title"), 280, 64, 720, 424, () => Hide(family.Window));
        var familyName = UiElements.Text(family.Window.Root.transform, "FamilyName", WorkroomComponentTemplates.Text("assembly_title", template.Name), font, 13);
        UiElements.Place(familyName.gameObject, 444, 46, 248, 30); WorkroomPanelSkin.Label(familyName, 13);
        familyName.overflowMode = TextOverflowModes.Ellipsis;
        family.Hint = UiElements.Text(family.Window.Root.transform, "Hint", "", font, 11, true);
        family.Hint.enableWordWrapping = true; WorkroomPanelSkin.Label(family.Hint, 10.5f, .5f);
        UiElements.Place(family.Hint.gameObject, 380, 354, 312, 32);
        family.Window.Picker.EnableMissing(188, 354, 184);
        family.EmptyStrip = WorkroomPanelSkin.Surface(family.Window.Root, "NeedBodyStrip", 216, 330, 476, 24);
        var needBody = UiElements.Text(family.EmptyStrip.transform, "Hint", WorkroomComponentTemplates.Text("need_body"), font, 11);
        UiElements.Stretch(needBody.gameObject); WorkroomPanelSkin.Label(needBody, 11, .7f);
        needBody.alignment = TextAlignmentOptions.Center; family.EmptyStrip.SetActive(false);
        AddSlot(canvas, family.Window, font, WorkroomComponentAssembly.Slot(template, "body"), template.PartName("body"), 18, 50, 134, 196, true).RouteBody = true;
        var cell = 0;
        foreach (var kind in template.Kinds.Where(kind => kind != "body"))
        for (var i = 0; i < template.MaxCount(kind); i++, cell++)
        {
            var label = template.PartName(kind) + (template.MaxCount(kind) > 1 ? (i+1).ToString() : "");
            var ui = AddSlot(canvas, family.Window, font, WorkroomComponentAssembly.Slot(template, kind, i), label,
                398+(cell%3)*94, 93+(cell/3)*130, 82, 90);
            PlacePart(ui, template.Key, kind, i);
            family.Content.Add((kind, i, ui));
        }
        family.Summary = UiElements.Text(family.Window.Root.transform, "Summary", "", font, 11, true);
        family.Summary.enableWordWrapping = true;
        family.Summary.alignment = TextAlignmentOptions.TopLeft;
        UiElements.Place(family.Summary.gameObject, 18, 282, 134, 76);
        WorkroomPanelSkin.Label(family.Summary, 10.5f, .7f); family.Summary.richText = true;
        if (template.Key == "psu")
        {
            // The compact summary (including capacitor count/rated/intact watts)
            // stay below source toggles and above status, beside all six slots.
            family.Summary.fontSize = 10;
            UiElements.Place(family.Summary.gameObject, 18, 282, 150, 76);
        }
        family.Status = Result(family.Window.Root, font, 18, 360, 134, 30);
        family.AutoFill = new WorkroomAutoFillUi(canvas, family.Window, font, template.Key, false).FillButton;
        family.Assemble = ActionButton(canvas, family.Window.Root, font, "Assemble", "assemble", 388, 396, 150,
            () => AssembleFamily(family));
        family.Return = ActionButton(canvas, family.Window.Root, font, "ReturnAll", "return_all", 544, 396, 160,
            () => placement.ReturnSlots(WorkroomComponentAssembly.Slots(template), epoch));
        UiElements.Place(family.Assemble, 388, 392, 150, 30); UiElements.Place(family.Return, 544, 392, 160, 30);
        WorkroomPanelSkin.Style(family.Assemble, WorkroomPanelSkin.SkinStyle.Primary);
        return family;
    }

    private void AssembleFamily(FamilyView family)
    {
        var commandEpoch = epoch;
        var result = assembly.Confirm(family.Preview?.Token);
        family.Preview = null; family.SummaryRevision = -1;
        if (result != ComponentAssemblyOutcome.Committed) return;
        // Only this successful command may reset its visible page. Empty slots
        // alone also occur during manual returns and failed operations.
        if (!placement.AutoReturn || placement.Storage.State.Epoch != commandEpoch ||
            !family.Window.Open || !ReferenceEquals(activeWindow, family.Window)) return;
        selectedFamily = null;
        assemblyMode = true;
        Activate(entry);
        Update(false);
    }

    private void BuildWorkbenchModes(Canvas canvas, TMP_FontAsset font, WorkroomAssemblyWindow window)
    {
        var processing = ActionButton(canvas, window.Root, font, "WorkbenchProcessing", "workbench_processing", 188, 46, 120, () => SwitchMode(false));
        var assembly = ActionButton(canvas, window.Root, font, "WorkbenchAssembly", "workbench_assembly", 316, 46, 120, () => SwitchMode(true));
        UiElements.Place(processing, 188, 46, 120, 30); UiElements.Place(assembly, 316, 46, 120, 30);
        WorkroomPanelSkin.Style(processing, WorkroomPanelSkin.SkinStyle.Ghost, true);
        WorkroomPanelSkin.Style(assembly, WorkroomPanelSkin.SkinStyle.Ghost, true);
        workbenchModes.Add(window, (processing, assembly));
    }

    private void Activate(WorkroomAssemblyWindow window)
    {
        if (ReferenceEquals(activeWindow, window) && window.Open) return;
        var position = activeWindow != null && OwnedUiCleanup.IsAlive(activeWindow.Root)
            ? UiElements.Rect(activeWindow.Root).anchoredPosition : UiElements.Rect(window.Root).anchoredPosition;
        Recycling.Close(); CancelDiscard(); InvalidateAssemblyViews(false);
        foreach (var other in Windows) other.Hide();
        activeWindow = window;
        UiElements.Rect(window.Root).anchoredPosition = position;
        window.Show(); CancelPreview();
    }

    private void SwitchMode(bool nextAssembly)
    {
        if (nextAssembly == assemblyMode || !placement.ReturnModeSlots(assemblyMode, epoch)) return;
        Recycling.Close(); CancelDiscard();
        assemblyMode = nextAssembly;
        previewText = ""; previewOffset = 0;
        Activate(assemblyMode ? selectedFamily?.Window ?? entry : disassemblyWindow);
        InvalidateAssemblyViews(assemblyMode || mode == PartProcessingMode.Disassemble);
        if (!assemblyMode && mode != PartProcessingMode.Recycle && mode != PartProcessingMode.Disassemble) processing.OpenPreview(mode);
        Update(false);
    }
    // The mat transfer has already returned old slots and staged the new item
    // in one custody transaction. Revealing it must never stage or return again.
    internal void ShowStaged(PlacementStageView plan)
    {
        epoch = workbenchEpoch = placement.Storage.State.Epoch;
        Recycling.Close(); CancelDiscard();
        assemblyMode = plan.Target == PlacementDestination.ComponentAssembly;
        if (assemblyMode)
            selectedFamily = families.First(family => family.Template.Key == plan.Family);
        else { mode = plan.ProcessingMode; if (mode != PartProcessingMode.Recycle && mode != PartProcessingMode.Disassemble) processing.OpenPreview(mode); }
        previewText = ""; previewOffset = 0;
        var target = assemblyMode ? selectedFamily!.Window : disassemblyWindow;
        Activate(target);
        InvalidateAssemblyViews(assemblyMode || mode == PartProcessingMode.Disassemble);
        target.Root.transform.SetAsLastSibling();
        Update(false);
    }

    private static void PlacePart(WorkroomAssemblySlotUi ui, string family, string kind, int index)
    {
        if (family == "gpu")
        {
            if (kind == "core") ui.Layout(216, 163, 102, 108);
            else ui.Layout(398+(index%3)*94, 93+(index/3)*130, 82, 90);
        }
        else if (family is "ram" or "psu") ui.Layout(214+(index%3)*154, 92+(index/3)*134, 132, 104);
        else if (family == "ssd")
        {
            if (kind == "controller") ui.Layout(216, 163, 108, 108);
            else ui.Layout(414+(index%2)*128, 92+(index/2)*132, 110, 102);
        }
        else if (family == "cooler") ui.Layout(kind == "thermal" ? 268 : 470, 122, 144, 164);
        else ui.Layout(348, 116, 184, 184);
    }

    private WorkroomAssemblySlotUi AddSlot(Canvas canvas, WorkroomAssemblyWindow parent, TMP_FontAsset font, string slot, string label,
        float x, float y, float width, float height, bool bodyPreview = false)
    {
        var ui = new WorkroomAssemblySlotUi(parent, canvas, parent.Root.transform, font, slot, label, x, y, width, height, bodyPreview);
        slots.Add(ui); return ui;
    }
    private static TextMeshProUGUI Result(GameObject parent, TMP_FontAsset font, float x, float y, float width, float height)
    {
        var result = UiElements.Text(parent.transform, "Result", "", font, 11, true);
        result.enableWordWrapping = true;
        WorkroomPanelSkin.Label(result, 10.5f, .5f); result.richText = false;
        UiElements.Place(result.gameObject, x, y, width, height); return result;
    }
    private static GameObject ActionButton(Canvas canvas, GameObject parent, TMP_FontAsset font, string name,
        string key, float x, float y, float width, Action action)
    {
        var button = WorkroomPanelSkin.Button(canvas, parent.transform, name, key == "" ? "" : WorkroomComponentTemplates.Text(key), font, 12, action);
        UiElements.Place(button, x, y, width, 26); WorkroomPanelSkin.Style(button, WorkroomPanelSkin.SkinStyle.Ghost); return button;
    }
    private static string ModeKey(PartProcessingMode mode) => mode switch
    {
        PartProcessingMode.Repair => "mode_repair",
        PartProcessingMode.Recycle => "mode_recycle",
        PartProcessingMode.Discard => "mode_discard",
        _ => "mode_disassemble"
    };
    private void InvalidateAssemblyViews(bool explicitOpen)
    {
        if (explicitOpen) assembly.OpenPreview(); else assembly.ResetPreviews();
        splitPreview = null; splitEpoch = splitRevision = -1; splitLocale = "";
        foreach (var family in families) { family.Preview = null; family.SummaryRevision = -1; }
    }
    private void CancelDiscard() => discardConfirmation = null;
    private void ExecuteProcessing()
    {
        if (mode == PartProcessingMode.Recycle) { Recycling.Commit(); return; }
        if (mode == PartProcessingMode.Disassemble)
        {
            CancelDiscard(); assembly.Confirm(splitPreview?.Token);
            splitPreview = null; splitRevision = -1; Update(false); return;
        }
        if (mode != PartProcessingMode.Discard)
        { CancelDiscard(); processing.Confirm(displaySnapshot?.Token); return; }
        if (discardConfirmation == null)
        { discardConfirmation = processing.PrepareDiscard(displaySnapshot?.Token); Update(false); return; }
        var confirmation = discardConfirmation;
        CancelDiscard();
        processing.ConfirmDiscard(confirmation);
        Update(false);
    }
    private void ScrollPreview(float delta)
    {
        previewOffset = Mathf.Clamp(previewOffset+delta, 0, Math.Max(0, previewHeight-ProcessingHeight));
        UiElements.Place(processingPreview.gameObject, 13, 6-previewOffset, ProcessingWidth, previewHeight);
    }
    private void Hide(WorkroomAssemblyWindow? window)
    {
        var wasOpen = window?.Open == true;
        if (ReferenceEquals(window, disassemblyWindow)) { Recycling.Close(); CancelDiscard(); processing.ResetPreviews(); }
        InvalidateAssemblyViews(false);
        window?.Hide(); CancelPreview();
        if (wasOpen) audio.Play("component_close");
    }
    internal void Show()
    {
        epoch = placement.Storage.State.Epoch;
        if (workbenchEpoch != epoch)
        {
            workbenchEpoch = epoch; activeWindow = null; selectedFamily = null; assemblyMode = false;
            var staged = families.FirstOrDefault(family => uiState.BoardTier(family.Template.Key) > 0);
            if (staged != null && uiState.At(WorkroomComponentAssembly.Disassembly) == null)
            { selectedFamily = staged; assemblyMode = true; }
        }
        Activate(assemblyMode ? selectedFamily?.Window ?? entry : disassemblyWindow);
        InvalidateAssemblyViews(assemblyMode || mode == PartProcessingMode.Disassemble);
        if (!assemblyMode && mode != PartProcessingMode.Recycle && mode != PartProcessingMode.Disassemble) processing.OpenPreview(mode);
        Update(false);
    }
    internal void Close() { InvalidateAssemblyViews(false); processing.ResetPreviews(); Recycling.Close(); CancelDiscard(); foreach (var window in Windows) window.Hide(); CancelPreview(); }
    internal void Release()
    {
        InvalidateAssemblyViews(false); processing.ResetPreviews();
        var cleanup = new OwnedUiCleanup();
        cleanup.Run("components.recycling", Recycling.Release);
        CancelDiscard();
        var index = 0;
        foreach (var window in Windows) cleanup.Run("components.window." + index++, window.Hide);
        cleanup.Run("components.preview", CancelPreview);
        cleanup.ThrowIfFailed();
    }
    internal void CloseTop()
    {
        var top = WorkroomWindowTools.TopOpen(Windows);
        if (top != null) Hide(top);
    }
    internal bool Hit(Vector2 point) => TopAt(point) != null;
    internal string? HitSlot(Vector2 point)
        => SlotAt(point)?.Target;
    private WorkroomAssemblySlotUi? SlotAt(Vector2 point)
    {
        var top = TopAt(point);
        return top == null ? null : slots.FirstOrDefault(slot => slot.Root.transform.parent.ReferenceKey() == top.Root.transform.ReferenceKey() && slot.Hit(point));
    }
    private WorkroomAssemblySlotUi? Compatible(WorkroomAssemblyWindow window, WorkroomItemCodec.Snapshot item) =>
        slots.FirstOrDefault(slot => slot.Root.activeInHierarchy && slot.Root.transform.parent.ReferenceKey() == window.Root.transform.ReferenceKey() &&
            slot.Enabled && uiState.At(slot.Slot) == null &&
            Exposed(slot, window) && (slot.RouteBody ? placement.CanRouteBody(item) : WorkroomComponentAssembly.Accepts(slot.Target, item, uiState.Driver.Storage.State.FindSlot)));
    internal string? ResolveBody(Vector2 point, WorkroomItemCodec.Snapshot item)
    {
        var top = TopAt(point);
        return top != null && !Recycling.Open && top.HitBody(point)
            ? Compatible(top, item)?.Target : null;
    }
    internal WorkroomStorageState.Record? HoveredItem(Vector2 point)
    {
        var slot = SlotAt(point);
        return slot == null ? null : uiState.At(slot.Slot);
    }
    private static Rect ScreenBounds(GameObject root) => WorkroomWindowTools.ScreenBounds(root);
    private bool Exposed(WorkroomAssemblySlotUi slot, WorkroomAssemblyWindow owner)
    {
        var bounds = ScreenBounds(slot.Root);
        var order = owner.Root.transform.GetSiblingIndex();
        // The storage face is another direct child of PanelReference. Include
        // foreground sibling faces so double-clicks obey the same occlusion as drops.
        var parent = owner.Root.transform.parent;
        for (var i = order+1; i < parent.childCount; i++)
        {
            var root = parent.GetChild(i).gameObject;
            if (root.activeInHierarchy && root.GetComponent<Image>()?.raycastTarget == true && ScreenBounds(root).Overlaps(bounds))
                return false;
        }
        return true;
    }
    internal bool QuickStage(string id, long generation)
    {
        var record = placement.Storage.State.Find(id);
        if (record?.Place != "room" || generation != placement.Storage.State.Epoch) return false;
        var top = Windows.Where(window => window.Open)
            .OrderByDescending(window => window.Root.transform.GetSiblingIndex()).FirstOrDefault();
        if (top == null) return false;
        if (ReferenceEquals(top, disassemblyWindow) && Recycling.Open) return Recycling.Add(new[] { id }, generation);
        var target = Compatible(top, record.Item);
        if (target == null)
        {
            uiState.Notice(audio, "quick_unavailable");
            return false;
        }
        var staged = placement.Stage(id, target.Target, generation, record.Item.Orientation);
        if (staged) InvalidateAssemblyViews(true);
        return staged;
    }
    internal void Update(bool allowPress)
    {
        if (!Open) return;
        epoch = placement.Storage.State.Epoch;
        if (assemblyMode)
        {
            var staged = families.FirstOrDefault(family => uiState.BoardTier(family.Template.Key) > 0);
            if (staged != null && !ReferenceEquals(staged, selectedFamily))
            { selectedFamily = staged; Activate(staged.Window); }
        }
        var top = TopAt(Input.mousePosition);
        foreach (var window in Windows) window.Update(allowPress && ReferenceEquals(window, top));
        epoch = placement.Storage.State.Epoch;
        if (discardConfirmation != null && (!disassemblyWindow.Open || mode != PartProcessingMode.Discard ||
            !processing.IsDiscardPending(discardConfirmation))) CancelDiscard();
        if (revision != placement.Storage.State.Revision || generation != epoch)
        {
            var text = string.Join("", placement.Storage.State.Items.Where(record => record.Place == "slot").Select(record => record.Item.DisplayName));
            UiFonts.Require((text) + (text)); revision = placement.Storage.State.Revision; generation = epoch;
        }
        var enabled = uiState.Ready(epoch);
        foreach (var pair in workbenchModes)
        {
            if (!pair.Key.Open) continue;
            pair.Value.Processing.GetComponent<Button>().interactable = enabled;
            pair.Value.Assembly.GetComponent<Button>().interactable = enabled;
            WorkroomPanelSkin.Selected(pair.Value.Processing, !assemblyMode);
            WorkroomPanelSkin.Selected(pair.Value.Assembly, assemblyMode);
        }
        foreach (var family in families)
        {
            var template = family.Template;
            if (!family.Window.Open) continue;
            var tier = uiState.BoardTier(template.Key);
            family.EmptyStrip.SetActive(tier == 0);
            family.Hint.gameObject.SetActive(tier > 0);
            family.Window.Picker.SetMissingEnabled(enabled && tier > 0);
            foreach (var content in family.Content)
            {
                content.Ui.Root.SetActive(true);
                content.Ui.Enabled = tier > 0 && content.Index < template.Count(content.Kind, tier);
                PlacePart(content.Ui, template.Key, content.Kind, content.Index);
            }
            if (enabled && (family.Preview == null || family.SummaryEpoch != epoch || family.SummaryRevision != placement.Storage.State.Revision ||
                family.SummaryLocale != LanguageText.LocaleCode))
            {
                var snapshot = assembly.PreviewAssembly(template.Key, epoch);
                family.Preview = snapshot;
                family.Hint.text = tier == 0 ? WorkroomComponentTemplates.Text("need_body") :
                    WorkroomComponentTemplates.Text(template.Key == "psu" ? "assembly_power_hint" : "assembly_body_hint");
                if (family.Summary.text != snapshot.Summary)
                {
                    family.Summary.font = UiFonts.Require((snapshot.Summary) + (snapshot.Summary));
                    family.Summary.text = snapshot.Summary;
                }
                family.SummaryEpoch = epoch; family.SummaryRevision = placement.Storage.State.Revision;
                family.SummaryLocale = LanguageText.LocaleCode;
            }
            family.Status.text = "";
            family.Assemble.GetComponent<Button>().interactable = enabled && assembly.CanConfirm(family.Preview?.Token);
            family.AutoFill.GetComponent<Button>().interactable = WorkroomAutoFillUi.CanFill(uiState, template.Key, false, epoch);
            family.Return.GetComponent<Button>().interactable = enabled && WorkroomComponentAssembly.Slots(template).Any(slot => uiState.At(slot) != null);
        }
        foreach (var slot in slots) if (slot.Root.activeInHierarchy) slot.Refresh();
        entryStatus.text = WorkroomComponentTemplates.Text("need_body") + "\n" + PlacementAdapter.Text("return_hint");
        disassemblyStatus.text = "";
        if (allowPress && !Dragging && Input.GetMouseButtonDown(1) && !Recycling.Open)
            SlotAt(Input.mousePosition)?.ReturnOnRightClick();
        if (disassemblyWindow.Open)
        {
            var recycling = mode == PartProcessingMode.Recycle;
            disassemblyWindow.Picker.ShowAutoReturn(mode == PartProcessingMode.Repair);
            disassemblyWindow.Picker.SetInlineRecycling(recycling);
            if (recycling && !Recycling.Open) Recycling.Show();
            if (!recycling) Recycling.Close();
            var hasTarget = uiState.At(WorkroomComponentAssembly.Disassembly) != null;
            previewViewport.SetActive(!recycling && hasTarget);
            previewUp.SetActive(!recycling && hasTarget); previewDown.SetActive(!recycling && hasTarget);
            disassemblyStatus.gameObject.SetActive(!recycling);
            if (!recycling)
            {
                if (mode == PartProcessingMode.Disassemble)
                {
                    if (enabled && (splitPreview == null || splitEpoch != epoch || splitRevision != placement.Storage.State.Revision ||
                        splitLocale != LanguageText.LocaleCode))
                    {
                        splitPreview = assembly.PreviewSplit(epoch);
                        splitEpoch = epoch; splitRevision = placement.Storage.State.Revision; splitLocale = LanguageText.LocaleCode;
                    }
                    displayText = splitPreview?.RichText ?? "";
                    displayStatus = splitPreview?.Status ?? WorkroomComponentTemplates.Text("unavailable");
                }
                else
                {
                    var snapshot = processing.GetPreview(mode);
                    if (!ReferenceEquals(displaySnapshot, snapshot))
                    {
                        displaySnapshot = snapshot; displayText = snapshot.RichText;
                        displayStatus = snapshot.Allowed ? "" : snapshot.Outcome.Length > 0 ? snapshot.Outcome : snapshot.FullText;
                    }
                }
                disassemblyStatus.text = displayStatus;
                var preview = displayText;
                discardWarning.SetActive(discardConfirmation != null);
                if (discardConfirmation != null) preview = "<line-height=76>\n</line-height>" + preview;
                if (previewText != preview)
                {
                    previewText = preview; previewOffset = 0;
                    UiFonts.Require((preview) + (preview));
                    processingPreview.text = preview;
                    previewHeight = Math.Max(ProcessingHeight, processingPreview.GetPreferredValues(preview, ProcessingWidth, float.PositiveInfinity).y);
                    ScrollPreview(0);
                }
            }
            if (!recycling && allowPress && ReferenceEquals(top, disassemblyWindow) && !Dragging &&
                RectTransformUtility.RectangleContainsScreenPoint(UiElements.Rect(previewViewport), Input.mousePosition, null) && Input.mouseScrollDelta.y != 0)
                ScrollPreview(-Input.mouseScrollDelta.y*30);
            foreach (var pair in modeButtons)
            {
                var label = WorkroomComponentTemplates.Text(ModeKey(pair.Key));
                pair.Value.GetComponentInChildren<TextMeshProUGUI>().text = label;
                WorkroomPanelSkin.Selected(pair.Value, pair.Key == mode);
            }
            execute.GetComponentInChildren<TextMeshProUGUI>().text = WorkroomComponentTemplates.Text(
                discardConfirmation != null ? "discard_confirm" : ModeKey(mode));
            execute.GetComponent<Button>().interactable = enabled && (recycling ? Recycling.CanCommit : mode == PartProcessingMode.Disassemble ? assembly.CanConfirm(splitPreview?.Token) :
                displaySnapshot?.Allowed == true && displaySnapshot.Token?.Used == false);
            WorkroomPanelSkin.Style(execute, discardConfirmation != null ? WorkroomPanelSkin.SkinStyle.Danger : WorkroomPanelSkin.SkinStyle.Primary);
            take.GetComponent<Button>().interactable = enabled && uiState.At(WorkroomComponentAssembly.Disassembly) != null;
        }
    }

    internal void CancelPreview() => OwnedUiCleanup.Deactivate(ghostRoot);
    internal void RoomPreview(Sprite? sprite, Vector2 position, Vector2 size, Color color,
        int orientation, bool flipped, bool visible)
    {
        if (!Open || !visible || !UiElements.Alive(sprite)) { CancelPreview(); return; }
        WorkroomWindowTools.ShowPreview(ghostRoot, ghost, sprite, position, size, color, orientation, flipped);
    }
}
