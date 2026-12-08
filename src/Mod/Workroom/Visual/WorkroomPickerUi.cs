using System;
using PCExpansion.Presentation.Workroom;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PCExpansion;

/// <summary>Owner-local, read-only item browser. Only an explicit row click transfers custody.</summary>
internal sealed partial class WorkroomPickerUi
{
    private sealed class Row
    {
        internal GameObject Root = null!, Frame = null!, IconBackground = null!;
        internal Image Icon = null!;
        internal TextMeshProUGUI Name = null!, Detail = null!, Reason = null!;
        internal PlacementCandidate? Candidate;
        internal WorkroomAssemblySlotUi? Missing;
        internal string Failure = "";
    }
    private readonly WorkroomUiState uiState;
    private readonly WorkroomUiContext context;
    private static readonly string[] Keys = { "picker", "replace", "return", "close", "search", "clear", "tier_all", "tier", "only_available",
        "show_all", "state_all", "state_intact", "state_broken", "page", "empty_sources", "empty_filter", "empty_available", "available_count",
        "source_room", "source_box", "source_shop", "auto_return_on", "auto_return_off", "missing", "missing_row", "missing_none", "select_hint", "return_hint", "instance", "configuration", "incomplete_sources",
        "repair_all", "unrepairable", "bulk_recycle", "bulk_none", "bulk_added", "bulk_partial", "bulk_failed" };
    internal static string FontText => string.Join("", Keys.Select(key => Text(key, 0, 0, 0, 0))) +
        string.Join("", WorkroomQueryPresentation.Categories.Select(key => WorkroomStorage.Text("category." + key))) +
        string.Join("", new[] { "all", "dismantled", "component" }.Select(key => WorkroomStorage.Text("type." + key))) + "T0123456789↑↓✓—·GB" + WorkroomPanelSkin.FontText;
    internal static string Text(string key, params object[] args) => PlacementAdapter.Text(key, args);
    private readonly Canvas canvas;
    private readonly WorkroomAssemblyWindow owner;
    internal PlacementRuntime Placement => owner.Placement;
    private readonly TMP_FontAsset font;
    private readonly List<WorkroomAssemblySlotUi> slots = new();
    private readonly List<WorkroomAssemblySlotUi> waitingForIcon = new();
    private float retryIconsAt;
    private readonly List<GameObject> sourceButtons = new();
    private readonly List<GameObject> popupSources = new();
    private readonly List<Row> rows = new();
    private GameObject layer = null!, popup = null!, returnButton = null!, clear = null!, categoryButton = null!, typeButton = null!, tierButton = null!, stateButton = null!, availableButton = null!;
    private GameObject? missingButton, autoReturnButton;
    private GameObject unrepairableButton = null!;
    private Func<bool>? recyclingMode;
    private bool unrepairableOnly;
    private bool inlineRecycling;
    internal void SetInlineRecycling(bool active)
    {
        if (inlineRecycling == active) return;
        inlineRecycling = active;
        foreach (var button in sourceButtons) button.SetActive(!active);
    }
    private bool Recycling => target == WorkroomComponentAssembly.Disassembly && recyclingMode?.Invoke() == true;
    internal void EnableRecycling(Func<bool> mode) => recyclingMode = mode;
    private GameObject choices = null!;
    private readonly List<GameObject> choiceButtons = new();
    private Action<int>? choose;
    private int choicesClosedFrame = -1;
    private bool ChoicesOpen => OwnedUiCleanup.IsAlive(choices) && choices.activeSelf;
    private TextMeshProUGUI title = null!, footer = null!, empty = null!;
    private TMP_InputField search = null!;
    private bool displayedAutoReturn;
    private string autoReturnLocale = "";
    private string target = "", targetName = "", query = "", locale = "";
    private string pendingQuery = "";
    private float queryAt;
    private int page, category, type, tier, condition;
    private bool availableOnly = true, missingMode, candidatesComplete = true, repairSelection;
    private long epoch, revision = -1, countedRevision = -1;
    private int seenSources = -1, countedSources = -1;
    private string countedLocale = "";
    private List<PlacementCandidate> candidates = new();
    private readonly List<(PlacementCandidate Candidate, string Reason, int Priority)> visible = new();
    private readonly List<(WorkroomAssemblySlotUi Slot, int Available)> missing = new();
    private bool Open => OwnedUiCleanup.IsAlive(layer) && layer.activeSelf && owner.Open;

    internal WorkroomPickerUi(Canvas canvas, WorkroomAssemblyWindow owner, TMP_FontAsset font)
    {
        context = canvas.GetComponent<WorkroomUiOwner>().Context;
        this.canvas = canvas; this.owner = owner; this.font = font; uiState = owner.UiState;
        AddSources(owner.Root.transform, sourceButtons);
    }
    private void AddSources(Transform parent, List<GameObject> destination)
    {
        for (var i = 0; i < 3; i++)
        {
            var source = (PlacementSource)(1 << i);
            var key = new[] { "source_room", "source_box", "source_shop" }[i];
            destination.Add(Button(parent, "PickerSource" + i, 18 + i * 46, 252, 42, 24, Text(key), () =>
            {
                uiState.PickerSources ^= source; uiState.SourceRevision++;
                foreach (var instance in uiState.Pickers) instance.PaintSources();
                if (uiState.ActivePicker != null) { uiState.ActivePicker.page = 0; uiState.ActivePicker.Rebuild(true); }
            }, 10));
            WorkroomPanelSkin.Style(destination[destination.Count-1], WorkroomPanelSkin.SkinStyle.Ghost, true);
        }
        PaintSources();
    }
    private void PaintSources()
    {
        foreach (var buttons in new[] { sourceButtons, popupSources })
            for (var i = 0; i < buttons.Count; i++)
            {
                Set(buttons[i], Text(new[] { "source_room", "source_box", "source_shop" }[i]));
                WorkroomPanelSkin.Selected(buttons[i], (uiState.PickerSources & (PlacementSource)(1 << i)) != 0);
            }
    }
    internal void Register(WorkroomAssemblySlotUi slot) => slots.Add(slot);

    private (long Epoch, long Revision, long Layout, string Locale, string? Preview, bool Ready) paintedSlots;
    internal void RefreshSlots(bool ready)
    {
        var state = owner.Placement.Storage.State;
        var next = (state.Epoch, state.Revision, uiState.SlotLayoutVersion, LanguageText.LocaleCode, uiState.PreviewSlot, ready);
        if (paintedSlots != next)
        {
            waitingForIcon.Clear();
            foreach (var slot in slots)
                if (slot.Root.activeInHierarchy && !slot.Refresh(ready)) waitingForIcon.Add(slot);
            paintedSlots = next;
        }
        else
        {
            if (waitingForIcon.Count == 0 || Time.unscaledTime < retryIconsAt) return;
            for (var i = waitingForIcon.Count - 1; i >= 0; i--)
            {
                var slot = waitingForIcon[i];
                if (!slot.Root.activeInHierarchy || slot.Refresh(ready)) waitingForIcon.RemoveAt(i);
            }
        }
        if (waitingForIcon.Count != 0) retryIconsAt = Time.unscaledTime + .25f;
    }
    internal bool RepairSelection => repairSelection;
    private bool AllowBrokenBodySelection => repairSelection ||
        target == WorkroomMachineAssembly.MainSlot(WorkroomMachineAssembly.Case) ||
        target == WorkroomMachineAssembly.MainSlot(WorkroomMachineAssembly.Motherboard);
    internal void EnableRepairSelection() => repairSelection = true;
    internal void EnableMissing(float x, float y, float width)
    {
        missingButton = Button(owner.Root.transform, "MissingParts", x, y, width, y < 36 ? 24 : 26, WorkroomPanelSkin.Text("open_slots", 0), () => ShowMissing());
    }
    internal void SetMissingEnabled(bool enabled)
    {
        if (missingButton != null) missingButton.SetActive(enabled);
    }
    internal void EnableAutoReturn()
    {
        autoReturnButton = Button(owner.Root.transform, "AutoReturn", 18, 282, 134, 26, "", () =>
        { Placement.AutoReturn = !Placement.AutoReturn; PaintAutoReturn(); }, 10);
        WorkroomPanelSkin.Style(autoReturnButton, WorkroomPanelSkin.SkinStyle.Ghost, true);
        PaintAutoReturn();
    }
    internal void ShowAutoReturn(bool visible) => autoReturnButton?.SetActive(visible);

    private void PaintAutoReturn()
    {
        if (autoReturnButton == null) return;
        if (autoReturnLocale == LanguageText.LocaleCode && displayedAutoReturn == Placement.AutoReturn) return;
        displayedAutoReturn = Placement.AutoReturn; autoReturnLocale = LanguageText.LocaleCode;
        Set(autoReturnButton, Text(Placement.AutoReturn ? "auto_return_on" : "auto_return_off"));
        WorkroomPanelSkin.Selected(autoReturnButton, Placement.AutoReturn);
    }
    private BatchServicePanel? service;
    private int scanQuality;
    internal void ShowService(BatchServicePanel panel)
    {
        service = panel;
        target = "";
        targetName = panel.Melting ? LanguageText.Get("production.cycle.load_metal") : LanguageText.Get("production.service.picker");
        if (panel.BoxOnly) { category = type = tier = condition = 0; availableOnly = !panel.Scanning; query = pendingQuery = ""; if (search != null) search.SetTextWithoutNotify(""); }
        missingMode = false;
        page = 0;
        OpenPopup();
    }

    internal void ShowSlot(WorkroomAssemblySlotUi slot)
    {
        if (!owner.Open || !slot.Enabled || (global::ItemMouseDragHandler.current?.Native().isDragging ?? false)) return;
        service = null;
        target = slot.Target; targetName = slot.EmptyName;
        if (Recycling) { condition = 2; unrepairableOnly = true; }
        missingMode = false; page = 0; OpenPopup();
    }
    private void ShowMissing()
    {
        if (!owner.Open || (global::ItemMouseDragHandler.current?.Native().isDragging ?? false)) return;
        service = null;
        missingMode = true; page = 0; OpenPopup();
    }
    private void OpenPopup()
    {
        CloseActive(uiState); WorkroomAutoFillUi.CloseActive(uiState); EnsurePopup();
        epoch = owner.Placement.Storage.State.Epoch; revision = -1;
        uiState.ActivePicker = this; uiState.PickerPointerOwned = true; uiState.PickerNeutralFrames = 0;
        owner.BringToFront(); layer.SetActive(true); layer.transform.SetAsLastSibling();
        uiState.PreviewSlot = null; Rebuild(true);
    }
    private void EnsurePopup()
    {
        if (OwnedUiCleanup.IsAlive(layer)) return;
        layer = UiElements.New("PickerLayer", owner.Root.transform); UiElements.Stretch(layer);
        var dim = UiElements.Image(layer.transform, "Dim", new Color(.039f,.055f,.047f,.45f), false);
        UiElements.Place(dim.gameObject, 0, 0, 720, 424);
        var blocker = UiElements.Image(layer.transform, "DismissPicker", Color.clear, true);
        UiElements.Place(blocker.gameObject, -8192, -8192, 16384, 16384);
        var dismiss = blocker.gameObject.AddComponent<Button>(); dismiss.targetGraphic = blocker;
        dismiss.transition = Selectable.Transition.None; dismiss.navigation = new Navigation { mode = Navigation.Mode.None };
        dismiss.onClick.AddListener(NativeGameAccess.Action(context.Bind(() => { if (service == null) CloseActive(uiState); })));
        popup = WorkroomPanelSkin.Panel(layer, "Picker", 176, 46, 528, 340, new Color(.110f,.149f,.133f,1), 8);
        popup.GetComponent<Image>().raycastTarget = true;
        title = Label(popup.transform, "Title", 12, 4, 330, 24, 13);
        WorkroomPanelSkin.Label(title, 13, 1, true);
        returnButton = Button(popup.transform, "ReturnSlot", 350, 4, 114, 24, Text("return"), () =>
        {
            if (epoch != owner.Placement.Storage.State.Epoch) { CloseActive(uiState); return; }
            var slot = slots.FirstOrDefault(s => s.Target == target);
            if (Placement.ReturnSlots(new[] { slot?.Slot ?? target }, epoch)) CloseActive(uiState); else Rebuild(true);
        });
        Button(popup.transform, "ClosePicker", 470, 4, 46, 24, "Esc", () => CloseActive(uiState));
        search = MakeSearch(popup.transform);
        clear = Button(popup.transform, "ClearPickerFilters", 390, 34, 126, 28, Text("clear"), ClearFilters);
        categoryButton = Button(popup.transform, "Category", 12, 68, 100, 26, "", () => ShowChoices(
            WorkroomQueryPresentation.Categories.Select(key => WorkroomStorage.Text("category." + key)).ToArray(), category, value => category = value), 10);
        typeButton = Button(popup.transform, "Type", 118, 68, 86, 26, "", () => { type = (type + 1) % 3; Filter(); }, 10);
        tierButton = Button(popup.transform, "Tier", 210, 68, 66, 26, "", () => ShowChoices(
            Enumerable.Range(0, 6).Select(value => value == 0 ? Text("tier_all") : Text("tier", value)).ToArray(), tier, value => tier = value), 10);
        stateButton = Button(popup.transform, "State", 282, 68, 100, 26, "", () => { condition = (condition + 1) % 3; if (condition == 1) unrepairableOnly = false; Filter(); }, 10);
        availableButton = Button(popup.transform, "Available", 388, 68, 128, 26, "", () => { availableOnly = !availableOnly; Filter(); }, 10);
        unrepairableButton = Button(popup.transform, "Unrepairable", 118, 100, 136, 26, "", () =>
        { unrepairableOnly = !unrepairableOnly; if (unrepairableOnly) condition = 2; Filter(); }, 10);
        for (var i = 0; i < 4; i++)
        {
            var row = new Row();
            row.Root = Button(popup.transform, "PickerRow" + i, 12, 100 + i * 51, 504, 49, "", () => Pick(row), 10);
            WorkroomPanelSkin.Card(row.Root);
            row.IconBackground = WorkroomPanelSkin.Panel(row.Root, "IconBackground", 4, 3, 42, 41, new Color(.165f,.220f,.192f,1), 5);
            row.Icon = UiElements.Image(row.IconBackground.transform, "Icon", Color.white, false); row.Icon.preserveAspect = true;
            UiElements.Place(row.Icon.gameObject, 0, 0, 42, 41);
            row.Name = Label(row.Root.transform, "Name", 52, 1, 444, 25, 13);
            row.Detail = Label(row.Root.transform, "Detail", 52, 25, 444, 23, 10);
            row.Reason = Label(row.Root.transform, "Reason", 52, 35, 444, 14, 10);
            WorkroomPanelSkin.Label(row.Detail, 10.5f, .5f); WorkroomPanelSkin.Label(row.Reason, 10.5f, .5f);
            row.Frame = WorkroomCandidateHighlight.Frame(row.Root.transform, "PickerCompatible"); row.Frame.SetActive(false);
            rows.Add(row);
        }
        empty = Label(popup.transform, "Empty", 24, 122, 480, 160, 12); empty.enableWordWrapping = true;
        WorkroomPanelSkin.Label(empty, 12, .35f); empty.alignment = TextAlignmentOptions.Center;
        Button(popup.transform, "Previous", 12, 310, 46, 24, "↑", () => { page--; RenderRows(); });
        Button(popup.transform, "Next", 470, 310, 46, 24, "↓", () => { page++; RenderRows(); });
        footer = Label(popup.transform, "Page", 64, 310, 400, 24, 11);
        footer.alignment = TextAlignmentOptions.Center;
        AddSources(layer.transform, popupSources);
        choices = UiElements.New("PickerChoices", layer.transform); UiElements.Stretch(choices);
        var choiceBlocker = UiElements.Image(choices.transform, "DismissChoices", Color.clear, true);
        UiElements.Place(choiceBlocker.gameObject, -8192, -8192, 16384, 16384);
        var closeChoices = choiceBlocker.gameObject.AddComponent<Button>(); closeChoices.targetGraphic = choiceBlocker;
        closeChoices.transition = Selectable.Transition.None; closeChoices.navigation = new Navigation { mode = Navigation.Mode.None };
        closeChoices.onClick.AddListener(NativeGameAccess.Action(context.Bind(HideChoices)));
        var choicePanel = WorkroomPanelSkin.Panel(choices, "Options", 188, 144, 504, 140, new Color(.12f,.19f,.16f,1), RenderingGeometry.WindowRadius);
        choicePanel.GetComponent<Image>().raycastTarget = true;
        for (var i = 0; i < WorkroomQueryPresentation.Categories.Length; i++)
        {
            var index = i;
            choiceButtons.Add(Button(choicePanel.transform, "Option" + i, 6 + i % 3 * 164, 6 + i / 3 * 32, 160, 28, "", () =>
            {
                if (serviceChoosingRegions) { ToggleServiceRegion(index); return; }
                var selection = choose; HideChoices(); selection?.Invoke(index); Filter();
            }, 11));
        }
        choices.SetActive(false);
        layer.SetActive(false);
    }
    private void ShowChoices(string[] labels, int selected, Action<int> selection)
    {
        if (!Open || missingMode) return;
        Blur(); serviceChoosingRegions = false; choose = selection;
        for (var i = 0; i < choiceButtons.Count; i++)
        {
            choiceButtons[i].SetActive(i < labels.Length);
            if (i >= labels.Length) continue;
            Set(choiceButtons[i], labels[i]); WorkroomPanelSkin.Selected(choiceButtons[i], i == selected);
        }
        UiElements.Place(choices.transform.Find("Options").gameObject, 188, 144, 504, 12 + ((labels.Length + 2) / 3) * 32);
        choices.SetActive(true); choices.transform.SetAsLastSibling();
        LayoutChoices(labels.Length);
    }
    private void HideChoices()
    {
        if (!ChoicesOpen) return;
        choicesClosedFrame = Time.frameCount; choose = null; serviceChoosingRegions = false; OwnedUiCleanup.Deactivate(choices);
    }
    private TMP_InputField MakeSearch(Transform parent)
    {
        var background = UiElements.Image(parent, "PickerSearch", WorkroomPanelSkin.Field, true);
        UiSurfaceAssets.Fill(background, 6); background.gameObject.SetActive(false);
        UiElements.Place(background.gameObject, 12, 34, 372, 28);
        var edge = UiElements.Image(background.transform, "SearchEdge", new Color(.2f,.259f,.227f,1), false);
        UiSurfaceAssets.Outline(edge,6); UiElements.Stretch(edge.gameObject);
        var viewport = UiElements.New("TextViewport", background.transform); UiElements.Place(viewport, 8, 2, 356, 24);
        viewport.AddComponent<RectMask2D>();
        var text = Label(viewport.transform, "Text", 0, 0, 356, 24, 13);
        var placeholder = Label(viewport.transform, "Placeholder", 0, 0, 356, 24, 12); placeholder.text = Text("search");
        WorkroomPanelSkin.Label(placeholder, 12.5f, .35f);
        var input = background.gameObject.AddComponent<TMP_InputField>(); input.targetGraphic = background;
        input.textViewport = UiElements.Rect(viewport); input.textComponent = text; input.placeholder = placeholder; input.fontAsset = font;
        input.pointSize = 13; input.lineType = TMP_InputField.LineType.SingleLine; input.contentType = TMP_InputField.ContentType.Standard;
        input.characterLimit = 120; input.richText = false; input.restoreOriginalTextOnEscape = false;
        input.navigation = new Navigation { mode = Navigation.Mode.None }; input.transition = Selectable.Transition.None;
        input.customCaretColor = true; input.caretColor = new Color(.96f,.94f,.80f,1); input.selectionColor = new Color(.48f,.59f,.35f,.65f);
        input.text = ""; background.gameObject.SetActive(true); return input;
    }
    private TextMeshProUGUI Label(Transform parent, string name, float x, float y, float width, float height, int size)
    {
        var label = UiElements.Text(parent, name, "", font, size, true); label.richText = false;
        label.overflowMode = TextOverflowModes.Ellipsis; label.enableWordWrapping = false;
        UiElements.Place(label.gameObject, x, y, width, height); WorkroomPanelSkin.Label(label, size, size < 13 ? .5f : 1); return label;
    }
    private GameObject Button(Transform parent, string name, float x, float y, float width, float height, string text, Action click, int size = 11)
    {
        var button = WorkroomPanelSkin.Button(canvas, parent, name, text, font, size, click);
        UiElements.Place(button, x, y, width, height);
        WorkroomPanelSkin.Style(button, WorkroomPanelSkin.SkinStyle.Ghost,
            name is "Category" or "Type" or "Tier" or "State" or "Available" or "Unrepairable"); return button;
    }
    private static void Set(GameObject button, string text) => button.GetComponentInChildren<TextMeshProUGUI>().text = text;
    private void ClearFilters()
    {
        category = type = tier = 0; condition = Recycling ? 2 : 0;
        unrepairableOnly = Recycling; availableOnly = service?.Scanning != true; query = ""; search.text = "";
        if (service?.BoxOnly != true && uiState.PickerSources == 0)
        {
            uiState.PickerSources = PlacementSource.All; uiState.SourceRevision++; PaintSources();
            page = 0; Rebuild(true); return;
        }
        Filter();
    }
    private void Filter()
    {
        // Explicit filter actions apply the committed input immediately.
        if (Input.compositionString.Length == 0) query = pendingQuery = (search.text ?? "").Trim();
        page = 0; Rebuild(false);
    }
    private void Rebuild(bool capture)
    {
        if (!Open) return;
        if (epoch != owner.Placement.Storage.State.Epoch) { CloseActive(uiState); return; }
        if (capture) { var result = Placement.Candidates(service?.BoxOnly == true ? PlacementSource.Box : uiState.PickerSources); candidates = result.Items.ToList(); candidatesComplete = result.Complete; }
        else if (!Placement.BeginQuery()) candidatesComplete = false;
        revision = owner.Placement.Storage.State.Revision; seenSources = uiState.SourceRevision; locale = LanguageText.LocaleCode;
        scanQuality = service?.ScanQuality ?? 0;
        visible.Clear();
        if (missingMode) CountMissing(candidates);
        else foreach (var candidate in candidates)
        {
            if (service?.Scanning == true && !service.ListsSample(candidate)) continue;
            var item = candidate.Item;
            if (category > 0 && WorkroomStorageCatalog.CategoryFor(item.Identifier) != WorkroomQueryPresentation.Categories[category]) continue;
            if (type > 0 && WorkroomStorageCatalog.TypeFor(item) != new[] { "all", "dismantled", "component" }[type]) continue;
            if (tier > 0 && Tier(item) != tier) continue;
            if (condition == 1 && !WorkroomComponentAssembly.Intact(item) || condition == 2 && WorkroomComponentAssembly.Intact(item)) continue;
            if (query.Length > 0 && item.DisplayName.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 &&
                item.Identifier.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 && Details(candidate).IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
            if (Recycling && (!BatchRecyclingAdapter.Eligible(item) || !RecyclingFilter.MatchesRepairability(item, unrepairableOnly))) continue;
            var reason = service == null ? Placement.Reason(target, candidate, AllowBrokenBodySelection) : service.Reason(candidate);
            if (!availableOnly || reason.Length == 0) visible.Add((candidate, reason, service?.Priority(candidate, reason) ?? 0));
        }
        visible.Sort(CompareVisible);
        var occupied = slots.FirstOrDefault(s => s.Target == target);
        title.text = service != null ? targetName : missingMode ? WorkroomPanelSkin.Text("open_slots", missing.Count) : Text(occupied != null && uiState.At(occupied.Slot) != null ? "replace" : "picker", targetName);
        returnButton.SetActive(!missingMode && occupied != null && uiState.At(occupied.Slot) != null);
        Set(categoryButton, WorkroomStorage.Text("category." + WorkroomQueryPresentation.Categories[category]));
        Set(typeButton, WorkroomStorage.Text("type." + new[] { "all", "dismantled", "component" }[type]));
        Set(tierButton, tier == 0 ? Text("tier_all") : Text("tier", tier));
        Set(stateButton, Text(new[] { "state_all", "state_intact", "state_broken" }[condition]));
        WorkroomPanelSkin.Selected(categoryButton, category > 0); WorkroomPanelSkin.Selected(typeButton, type > 0);
        WorkroomPanelSkin.Selected(tierButton, tier > 0); WorkroomPanelSkin.Selected(stateButton, condition > 0);
        Set(availableButton, Text(availableOnly ? "only_available" : "show_all")); WorkroomPanelSkin.Selected(availableButton, availableOnly);
        foreach (var control in new[] { search.gameObject, clear, categoryButton, typeButton, tierButton, stateButton, availableButton }) control.SetActive(!missingMode);
        unrepairableButton.SetActive(Recycling && !missingMode);
        if (Recycling)
        {
            Set(unrepairableButton, Text(unrepairableOnly ? "unrepairable" : "repair_all"));
            WorkroomPanelSkin.Selected(unrepairableButton, true);
        }
        LayoutFilters();
        RenderRows();
    }
    internal static int CompareVisible((PlacementCandidate Candidate, string Reason, int Priority) left,
        (PlacementCandidate Candidate, string Reason, int Priority) right)
    {
        var rank = left.Priority.CompareTo(right.Priority);
        return rank != 0 ? rank : WorkroomQueryWindow.CompareAvailability(left, right,
            static entry => entry.Reason.Length > 0, static entry => entry.Candidate.Item.DisplayName);
    }
    private void LayoutFilters()
    {
        if (service != null) { LayoutService(); return; }
        HideServiceControls();
        layer.transform.Find("Dim").gameObject.SetActive(true);
        foreach (var button in sourceButtons) button.SetActive(!inlineRecycling);
        for (var i = 0; i < popupSources.Count; i++)
        {
            var button = popupSources[i];
            button.transform.SetParent(layer.transform, false);
            UiElements.Place(button, 18 + i * 46, 252, 42, 24);
        }
        UiElements.Place(popup, 176, 46, 528, Recycling && !missingMode ? 372 : 340);
        UiElements.Place(categoryButton, 12, 68, Recycling ? 190 : 100, 26);
        UiElements.Place(typeButton, Recycling ? 208 : 118, 68, Recycling ? 160 : 86, 26);
        UiElements.Place(tierButton, Recycling ? 374 : 210, 68, Recycling ? 142 : 66, 26);
        UiElements.Place(stateButton, Recycling ? 12 : 282, Recycling ? 100 : 68, 100, 26);
        UiElements.Place(availableButton, Recycling ? 260 : 388, Recycling ? 100 : 68, 128, 26);
        var controlsY = Recycling && !missingMode ? 342 : 310;
        UiElements.Place(popup.transform.Find("Previous").gameObject, 12, controlsY, 46, 24);
        UiElements.Place(popup.transform.Find("Next").gameObject, 470, controlsY, 46, 24);
        UiElements.Place(footer.gameObject, 64, controlsY, 400, 24);
    }
    private static int Tier(WorkroomItemCodec.Snapshot item) => item.Nodes.Count > 0 ? WorkroomComponentAssembly.Configuration(item) : ComponentCatalog.Find(item.Identifier)?.Tier ?? 0;
    internal static string Details(PlacementCandidate candidate)
    {
        var item = candidate.Item;
        var capacity = item.Nodes.Count > 0 ? WorkroomComponentAssembly.Capacity(item) : 0;
        var configuration = item.Nodes.FirstOrDefault()?.Machine?.Parts.Select(p => p.Item.DisplayName) ??
            item.Nodes.FirstOrDefault()?.Composition?.Select(p => p.DisplayName) ?? Enumerable.Empty<string>();
        return PlacementPresentation.CandidateDetails(Text("tier", Tier(item)),
            Text(WorkroomComponentAssembly.Intact(item) ? "state_intact" : "state_broken"), candidate.SourceName,
            Text("instance", candidate.Id.Length <= 8 ? candidate.Id : candidate.Id.Substring(candidate.Id.Length - 8)),
            capacity > 0 ? capacity + "GB" : "", configuration.Any() ? Text("configuration", string.Join("/", configuration)) : "");
    }
    private void RenderRows()
    {
        if (!Open) return;
        var total = missingMode ? missing.Count : visible.Count;
        var window = WorkroomQueryWindow.Paged(total, rows.Count, page);
        page = window.Page - 1;
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i]; var index = window.Offset + i;
            row.Root.SetActive(index < total); row.Candidate = null; row.Missing = null; row.Frame.SetActive(false);
            if (index >= total) continue;
            UiElements.Place(row.Root, 12, (missingMode ? 40 : service != null || Recycling ? 132 : 100) + i * (missingMode ? 66 : 51), 504, missingMode ? 60 : 49);
            if (missingMode)
            {
                var entry = missing[index]; row.Missing = entry.Slot;
                row.IconBackground.SetActive(false);
                UiElements.Place(row.Name.gameObject, 14, 3, 476, 26);
                UiElements.Place(row.Detail.gameObject, 14, 29, 476, 28);
                row.Reason.gameObject.SetActive(false);
                row.Icon.gameObject.SetActive(false); row.Name.text = entry.Slot.EmptyName;
                row.Detail.text = Text("missing_row", entry.Available) + (entry.Available > 0 ? "" : " · " + WorkroomPanelSkin.Text("no_candidates")); row.Reason.text = "";
                row.Reason.color = entry.Available > 0 ? WorkroomPanelSkin.Teal : WorkroomPanelSkin.Rust;
                WorkroomPanelSkin.Opacity(row.Root, entry.Available > 0 ? 1 : .75f);
                WorkroomPanelSkin.Selected(row.Root, entry.Available > 0); continue;
            }
            var entryItem = visible[index]; row.Candidate = entryItem.Candidate; row.Failure = entryItem.Reason;
            row.IconBackground.SetActive(true);
            UiElements.Place(row.Name.gameObject, 52, 1, 444, 25);
            UiElements.Place(row.Detail.gameObject, 52, 25, 444, 23);
            row.Reason.gameObject.SetActive(false);
            WorkroomPanelSkin.Opacity(row.Root, entryItem.Reason.Length == 0 ? 1 : .75f);
            row.Icon.sprite = WorkroomInventoryUi.Icon(entryItem.Candidate.Item); row.Icon.gameObject.SetActive(UiElements.Alive(row.Icon.sprite));
            if (row.Icon.gameObject.activeSelf) WorkroomItemSprite.Pose(row.Icon, entryItem.Candidate.Item.Orientation, entryItem.Candidate.Item.Flipped, service != null ? new Vector2(32,32) : new Vector2(42,41));
            row.Name.text = entryItem.Candidate.Item.DisplayName;
            row.Detail.text = entryItem.Reason.Length == 0 ? Details(entryItem.Candidate) : entryItem.Reason;
            row.Detail.color = entryItem.Reason.Length == 0 ? WorkroomPanelSkin.Ink :
                service?.Scanning == true ? new Color32(255, 218, 142, 255) : WorkroomPanelSkin.Rust;
            row.Reason.text = "";
            if (service != null) LayoutServiceRow(row, i);
            var selected = service?.Contains(entryItem.Candidate) == true;
            WorkroomPanelSkin.Selected(row.Root, selected);
            row.Frame.SetActive(service != null ? selected : entryItem.Reason.Length == 0 && target != WorkroomComponentAssembly.Disassembly);
        }
        empty.gameObject.SetActive(total == 0);
        empty.text = !candidatesComplete ? Text("incomplete_sources") : missingMode ? Text("missing_none") : service?.BoxOnly != true && uiState.PickerSources == 0 ? Text("empty_sources") : candidates.Count == 0 ? Text("empty_available") : Text("empty_filter");
        if (total == 0 && candidatesComplete && service?.BoxOnly == true && !service.Melting &&
            !candidates.Any(service.ListsSample))
            empty.text = LanguageText.Get("production.cycle.empty_samples");
        popup.transform.Find("Previous").gameObject.SetActive(window.Pages > 1);
        popup.transform.Find("Next").gameObject.SetActive(window.Pages > 1);
        footer.text = (window.Pages > 1 ? Text("page", window.Page, window.Pages) + " · " : "") +
            Text("available_count", missingMode ? missing.Sum(m => m.Available) : visible.Count(v => v.Reason.Length == 0), total);
        if (!candidatesComplete) footer.text += " · " + Text("incomplete_sources");
        if (service != null) PaintServiceCount(window.Page, window.Pages, total);
        var text = title.text + footer.text + empty.text + string.Join("", rows.Where(r => r.Root.activeSelf).Select(r => r.Name.text + r.Detail.text + r.Reason.text));
        UiFonts.Require((text) + (text));
    }
    private void Pick(Row row)
    {
        if (!Open || epoch != owner.Placement.Storage.State.Epoch) { CloseActive(uiState); return; }
        if (row.Missing != null) { ShowSlot(row.Missing); return; }
        if (row.Candidate == null) return;
        if (revision != owner.Placement.Storage.State.Revision) { Rebuild(true); return; }
        if (service != null)
        {
            service.Toggle(row.Candidate);
            Rebuild(false);
            return;
        }
        var reason = Placement.Reason(target, row.Candidate, AllowBrokenBodySelection);
        if (reason.Length > 0) { owner.Placement.Storage.NotifyText(reason); Rebuild(true); return; }
        if (Placement.Select(row.Candidate, target, epoch, AllowBrokenBodySelection)) CloseActive(uiState); else Rebuild(true);
    }
    private IEnumerable<WorkroomAssemblySlotUi> EmptyInternalSlots => slots.Where(slot => slot.Root.activeInHierarchy && slot.Enabled &&
        slot.Slot != WorkroomComponentAssembly.Disassembly && !slot.IsBody &&
        uiState.At(slot.Slot) == null);
    private void CountMissing(List<PlacementCandidate> all)
    {
        missing.Clear();
        foreach (var slot in EmptyInternalSlots.GroupBy(s => s.Slot).Select(g => g.First()))
            missing.Add((slot, all.Count(candidate => Placement.Reason(slot.Target, candidate).Length == 0)));
        countedRevision = owner.Placement.Storage.State.Revision; countedSources = uiState.SourceRevision; countedLocale = LanguageText.LocaleCode;
        if (missingButton != null) Set(missingButton, WorkroomPanelSkin.Text("open_slots", missing.Count));
    }
    internal static IEnumerable<string> HighlightSlots(WorkroomUiState uiState) => uiState.Pickers.Where(instance => instance.slots.Any(slot =>
        slot.IsBody && slot.Slot != WorkroomComponentAssembly.Disassembly && uiState.At(slot.Slot) != null))
        .SelectMany(instance => instance.EmptyInternalSlots).Select(slot => slot.Target).Distinct(StringComparer.Ordinal);
    internal static void UpdateAll(WorkroomUiState uiState, bool allowPress)
    {
        foreach (var instance in uiState.Pickers)
        {
            instance.PaintAutoReturn();
            if (instance.countedRevision != uiState.Driver.Storage.State.Revision || instance.countedSources != uiState.SourceRevision || instance.countedLocale != LanguageText.LocaleCode)
            {
                instance.PaintSources();
                // The badge is cheap. Native candidates are captured only when the missing list is opened.
                if (instance.missingButton != null) Set(instance.missingButton, WorkroomPanelSkin.Text("open_slots", instance.EmptyInternalSlots.Count()));
                instance.countedRevision = uiState.Driver.Storage.State.Revision; instance.countedSources = uiState.SourceRevision; instance.countedLocale = LanguageText.LocaleCode;
            }
        }
        var current = uiState.ActivePicker;
        if (current == null || !current.Open) return;
        if (allowPress && !Composing(uiState) && Input.GetKeyDown(KeyCode.Escape)) { CloseTop(uiState); return; }
        if (current.epoch != uiState.Driver.Storage.State.Epoch) { CloseActive(uiState); return; }
        if (current.revision != uiState.Driver.Storage.State.Revision || current.seenSources != uiState.SourceRevision || current.locale != LanguageText.LocaleCode ||
            current.scanQuality != (current.service?.ScanQuality ?? 0)) current.Rebuild(current.revision != uiState.Driver.Storage.State.Revision || current.seenSources != uiState.SourceRevision);
        if (Input.GetMouseButtonDown(0) && !RectTransformUtility.RectangleContainsScreenPoint(UiElements.Rect(current.search.gameObject), Input.mousePosition, null)) current.Blur();
        current.search.interactable = allowPress && !current.missingMode && !current.ChoicesOpen && current.choicesClosedFrame != Time.frameCount;
        if (!current.missingMode && Input.compositionString.Length == 0)
        {
            var value = (current.search.text ?? "").Trim();
            if (value != current.pendingQuery)
            { current.pendingQuery = value; current.queryAt = Time.realtimeSinceStartup + .15f; }
            var submit = allowPress && current.search.isFocused &&
                (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter));
            if (current.pendingQuery != current.query && (submit || Time.realtimeSinceStartup >= current.queryAt)) current.Filter();
        }
        if (allowPress && !current.ChoicesOpen && current.choicesClosedFrame != Time.frameCount && Input.mouseScrollDelta.y != 0 && RectTransformUtility.RectangleContainsScreenPoint(UiElements.Rect(current.popup), Input.mousePosition, null))
        { current.page += Input.mouseScrollDelta.y < 0 ? 1 : -1; current.RenderRows(); }
    }
    private void Blur()
    {
        if (!OwnedUiCleanup.IsAlive(search)) return;
        search.DeactivateInputField();
        var events = EventSystem.current;
        if (UiElements.Alive(events) && events.currentSelectedGameObject != null && events.currentSelectedGameObject.ReferenceKey() == search.gameObject.ReferenceKey())
            events.SetSelectedGameObject(null);
    }
    internal static bool CloseActive(WorkroomUiState uiState)
    {
        var current = uiState.ActivePicker; if (current == null) return false;
        if (current.service == null) current.Placement.ResetPreviews();
        current.HideChoices(); current.Blur(); uiState.PickerPointerOwned = true; uiState.PickerNeutralFrames = 0; uiState.PickerInputFrame = Time.frameCount;
        OwnedUiCleanup.Deactivate(current.layer); uiState.ActivePicker = null; return true;
    }
    internal static bool CloseTop(WorkroomUiState uiState)
    {
        if (uiState.PickerEscapeFrame == Time.frameCount) return true;
        if (uiState.ActivePicker == null) return false;
        uiState.PickerEscapeFrame = Time.frameCount;
        if (uiState.ActivePicker.ChoicesOpen) { uiState.ActivePicker.HideChoices(); return true; }
        return CloseActive(uiState);
    }
    internal static void CloseFor(WorkroomUiState uiState, WorkroomAssemblyWindow window)
    { if (uiState.ActivePicker != null && ReferenceEquals(uiState.ActivePicker.owner, window)) CloseActive(uiState); }
    internal static bool Composing(WorkroomUiState uiState) => uiState.ActivePicker?.Open == true && uiState.ActivePicker.search.isFocused && Input.compositionString.Length > 0;
    internal static bool OwnsInput(WorkroomUiState uiState)
    {
        if (uiState.ActivePicker != null)
        {
            if (!uiState.ActivePicker.Open || uiState.ActivePicker.epoch != uiState.ActivePicker.owner.Placement.Storage.State.Epoch) CloseActive(uiState);
            else return true;
        }
        if (!uiState.PickerPointerOwned || uiState.PickerInputFrame == Time.frameCount) return uiState.PickerPointerOwned;
        uiState.PickerInputFrame = Time.frameCount;
        var neutral = !Input.anyKey && Input.compositionString.Length == 0;
        for (var i = 0; i < 7; i++) neutral &= !Input.GetMouseButton(i) && !Input.GetMouseButtonDown(i) && !Input.GetMouseButtonUp(i);
        uiState.PickerNeutralFrames = neutral ? uiState.PickerNeutralFrames + 1 : 0;
        if (uiState.PickerNeutralFrames >= 2) uiState.PickerPointerOwned = false;
        return uiState.PickerPointerOwned;
    }
    internal static bool AllowsButton(WorkroomUiState uiState, GameObject button) => !OwnsInput(uiState) || uiState.ActivePicker != null && uiState.ActivePicker.choicesClosedFrame != Time.frameCount &&
        button.transform.IsChildOf(uiState.ActivePicker.ChoicesOpen ? uiState.ActivePicker.choices.transform : uiState.ActivePicker.layer.transform) ||
        uiState.ActivePicker != null && uiState.ActivePicker.AllowsServiceControl(button);
    internal static void Release(WorkroomUiState uiState)
    { CloseActive(uiState); uiState.Pickers.Clear(); uiState.PickerPointerOwned = false; uiState.PickerNeutralFrames = 0; uiState.PickerInputFrame = -1; }
}
