using System;
using PCExpansion.Presentation.Workroom;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.Events;

namespace PCExpansion;

/// <summary>共用滚动目录，固定复用五行；店铺沿用原版拖动，工作间预览单独绘制。</summary>
internal sealed class WorkroomStorageUi
{
    internal const int Width = 540, Height = 400;
    private static readonly string[] categories = WorkroomQueryPresentation.Categories;
    private static readonly string[] conditions = { "all", "intact", "broken" };
    private static readonly string[] types = { "all", "dismantled", "component" };
    private static readonly string[] assemblies = { "assembled", "unassembled", "all" };
    private static readonly Color ink = new(.933f,.918f,.867f,1);
    private static Color Ink(float alpha) => new(ink.r, ink.g, ink.b, alpha);
    private sealed class Row
    {
        internal GameObject Face = null!, Button = null!, State = null!;
        internal TextMeshProUGUI Label = null!, Count = null!, Value = null!;
        internal Image Icon = null!;
        internal Button Take = null!;
        internal string Id = "";
        internal long Epoch;
        internal GameObject Compatible = null!;
    }
    private readonly Row[] rows = new Row[5];
    private readonly List<GameObject> filterHeadings = new();
    private readonly GameObject body, face, filterLayer, filterPopup, clearFilters;
    private int filterGroup = -1; // -1: comprehensive; 0: category; 1: condition; 2: type; 3: assembly.
    private readonly TextMeshProUGUI summary, page, empty;
    private readonly TextMeshProUGUI[] headings = new TextMeshProUGUI[5];
    private static readonly string[] headingKeys = { "column_item", "column_state", "column_count", "column_value", "column_action" };
    private readonly GameObject[] filterChips = new GameObject[4];
    private readonly Button[] chipButtons = new Button[4];
    private readonly TextMeshProUGUI[] chipLabels = new TextMeshProUGUI[4];
    private readonly TextMeshProUGUI hint, collectLabel;
    private readonly Button collect, previous, next;
    private readonly Canvas canvas;
    private readonly WorkroomDragPreview preview;
    internal WorkroomDragPreview? RoomPreview => inRoom && body.activeInHierarchy ? preview : null;
    private readonly TMP_InputField search;
    private readonly TextMeshProUGUI searchHint, clearLabel, filterLabel;
    private readonly Button filterButton;
    private readonly GameObject[] categoryButtons = new GameObject[categories.Length], conditionButtons = new GameObject[conditions.Length], typeButtons = new GameObject[types.Length], assemblyButtons = new GameObject[assemblies.Length];
    private readonly TextMeshProUGUI[] categoryLabels = new TextMeshProUGUI[categories.Length], conditionLabels = new TextMeshProUGUI[conditions.Length], typeLabels = new TextMeshProUGUI[types.Length], assemblyLabels = new TextMeshProUGUI[assemblies.Length];
    private readonly TMP_FontAsset font;
    private readonly WorkroomItemInfo information;
    private int offset;
    private readonly StorageCrateClicks crateClicks = new();
    private bool inRoom;
    private IReadOnlyList<WorkroomStorageCatalog.Group> catalog = Array.Empty<WorkroomStorageCatalog.Group>();
    private readonly WorkroomStorageCatalog.Index catalogIndex = new();
    private readonly List<WorkroomStorageCatalog.Group> items = new();
    private string query = "", pendingQuery = "", category = "all", condition = "all", type = "all", assembly = "all";
    // View teardown (leaving the store, canvas recreation) is not a save-session boundary.
    // Keep managed filter values for this State; Epoch changes on Bind/Unbind, never on view disposal.
    private long queryDue;
    private bool popupOwned;
    private int popupFrame = -1, popupNeutralFrames;
    private bool filterDirty = true, keyboardOwned;
    private int inputFrame = -1, inputNeutralFrames;
    private long filterEpoch = -1;
    private int totalCount, matchingCount;
    private long revision = -1, epoch = -1;
    private int renderedOffset = -1;
    private long highlightedRevision = -1;
    private string? locale;

    private readonly WorkroomDriver owner;
    private readonly WorkroomUiState uiState;
    private readonly WorkroomUiContext context;
    internal WorkroomStorageUi(WorkroomDriver owner, Canvas canvas, GameObject face, TMP_FontAsset font)
    {
        this.owner = owner; uiState = owner.UiState; context = owner.UiContext;
        information = new WorkroomItemInfo(owner);
        this.canvas = canvas; this.face = face; this.font = font;
        body = UiElements.New("StorageContents", face.transform);
        UiElements.Stretch(body);
        hint = Label(body.transform, "StorageHint", WorkroomStorage.Text("hint"), 16, 36, 440, 15, 11.5f, Ink(.5f));
        var collectFace = Button(body.transform, "CollectCurrent", WorkroomStorage.Text("collect"), 12.5f,
            () => owner.Storage.CollectCurrent(inRoom, owner.Storage.State.Epoch), WorkroomPanelSkin.SkinStyle.Primary);
        UiElements.Place(collectFace, 420, 58, 104, 30);
        collect = collectFace.GetComponent<Button>();
        collectLabel = collectFace.GetComponentInChildren<TextMeshProUGUI>();
        search = MakeSearch(font, out searchHint);
        var filters = Button(body.transform, "Filters", WorkroomStorage.Text("filters"), 12, OpenFilters);
        UiElements.Place(filters, 324, 58, 88, 30);
        filterButton = filters.GetComponent<Button>();
        filterLabel = filters.GetComponentInChildren<TextMeshProUGUI>();
        for (var i = 0; i < filterChips.Length; i++)
        {
            var group = i;
            var chip = Button(body.transform, "FilterChip" + i, "", 10.5f, () => OpenFilters(group));
            UiElements.Place(chip, 16 + i * 94, 96, 88, 24);
            RoundButton(chip, 12);
            var label = chip.GetComponentInChildren<TextMeshProUGUI>();
            UiElements.Place(label.gameObject, 7, 0, 63, 24);
            label.alignment = TextAlignmentOptions.MidlineLeft;
            var chevron = UiElements.Image(chip.transform, "Chevron", Color.white, false);
            chevron.sprite = ServerRoomBrowserArt.GetIcon(ServerRoomBrowserArt.Icon.ChevronDown);
            UiElements.Place(chevron.gameObject, 72, 7, 10, 10);
            filterChips[i] = chip; chipButtons[i] = chip.GetComponent<Button>(); chipLabels[i] = label;
        }
        headings[0] = Label(body.transform, "ColumnItem", "", 56, 126, 230, 18, 10.5f, Ink(.35f));
        headings[1] = Label(body.transform, "ColumnState", "", 290, 126, 52, 18, 10.5f, Ink(.35f));
        headings[2] = Label(body.transform, "ColumnCount", "", 350, 126, 34, 18, 10.5f, Ink(.35f), TextAlignmentOptions.MidlineRight);
        headings[3] = Label(body.transform, "ColumnValue", "", 392, 126, 64, 18, 10.5f, Ink(.35f), TextAlignmentOptions.MidlineRight);
        headings[4] = Label(body.transform, "ColumnAction", "", 464, 126, 56, 18, 10.5f, Ink(.35f), TextAlignmentOptions.Midline);
        var divider = UiElements.Image(body.transform, "ColumnDivider", new Color(.639f,.655f,.561f,.14f), false);
        UiElements.Place(divider.gameObject, 16, 146, 508, 1);
        filterLayer = UiElements.New("FilterLayer", body.transform);
        UiElements.Stretch(filterLayer);
        // The transparent blocker consumes the entire dismissal gesture, even
        // outside the box. It never forwards the click to a covered item.
        var blocker = UiElements.Image(filterLayer.transform, "DismissFilters", Color.clear, true);
        UiElements.Place(blocker.gameObject, -8192, -8192, 16384, 16384);
        var dismiss = blocker.gameObject.AddComponent<Button>();
        dismiss.targetGraphic = blocker; dismiss.transition = Selectable.Transition.None;
        dismiss.navigation = new Navigation { mode = Navigation.Mode.None };
        dismiss.onClick.AddListener(NativeGameAccess.Action(context.Bind(() => CloseFilters())));
        var popup = WorkroomPanelSkin.Panel(filterLayer, "FilterPopup", 16, 120, 508, 142, new Color(.12f,.18f,.15f,1), RenderingGeometry.WindowRadius);
        filterPopup = popup;
        popup.GetComponent<Image>().raycastTarget = true;
        var clear = Button(popup.transform, "ClearFilters", WorkroomStorage.Text("clear_filters"), 12, ClearFilters);
        clearFilters = clear;
        var headingsText = new[] { WorkroomStorage.Text("category_all"), WorkroomStorage.Text("condition.all"), WorkroomStorage.Text("type.all"), WorkroomStorage.Text("assembly_all") };
        for (var i = 0; i < headingsText.Length; i++)
        {
            var top = i == 0 ? 8 : 74 + (i - 1) * 36;
            filterHeadings.Add(Label(popup.transform, "FilterGroup" + i, headingsText[i], 10, top, 92, 26, 11, Ink(.8f)).gameObject);
        }
        UiElements.Place(clear, 370, 186, 126, 26);
        clearLabel = clear.GetComponentInChildren<TextMeshProUGUI>();
        for (var i = 0; i < categories.Length; i++)
        {
            var key = categories[i];
            var button = Button(popup.transform, "Category" + key, CategoryName(key), 12,
                () => SelectFilter(0, key));
            UiElements.Place(button, 10 + i % 6 * 82, 10 + i / 6 * 32, 78, 28);
            RoundButton(button, 14);
            categoryButtons[i] = button; categoryLabels[i] = button.GetComponentInChildren<TextMeshProUGUI>();
        }
        for (var i = 0; i < conditions.Length; i++)
        {
            var key = conditions[i];
            var button = Button(popup.transform, "Condition" + key, WorkroomStorage.Text("condition." + key), 12,
                () => SelectFilter(1, key));
            UiElements.Place(button, 10 + i * 82, 74, 78, 28);
            RoundButton(button, 14);
            conditionButtons[i] = button; conditionLabels[i] = button.GetComponentInChildren<TextMeshProUGUI>();
        }
        for (var i = 0; i < types.Length; i++)
        {
            var key = types[i];
            var button = Button(popup.transform, "Type" + key, TypeName(key), 12,
                () => SelectFilter(2, key));
            UiElements.Place(button, 10 + (conditions.Length + i) * 82, 74, 78, 28);
            RoundButton(button, 14);
            typeButtons[i] = button; typeLabels[i] = button.GetComponentInChildren<TextMeshProUGUI>();
        }
        for (var i = 0; i < assemblies.Length; i++)
        {
            var key = assemblies[i];
            var button = Button(popup.transform, "Assembly" + key, WorkroomStorage.Text("assembly." + key), 12,
                () => SelectFilter(3, key));
            UiElements.Place(button, 10 + i * 82, 108, 78, 28);
            RoundButton(button, 14);
            assemblyButtons[i] = button; assemblyLabels[i] = button.GetComponentInChildren<TextMeshProUGUI>();
        }
        for (var i = 0; i < rows.Length; i++)
        {
            var row = new Row(); rows[i] = row;
            row.Face = UiElements.Image(body.transform, "Record" + i, new Color(.133f,.180f,.157f,1), false).gameObject;
            UiElements.Place(row.Face, 16, 150+i*38, 508, 38);
            var iconGround = UiElements.Image(row.Face.transform, "IconGround", new Color(.165f,.220f,.192f,1), false);
            UiSurfaceAssets.Fill(iconGround, 5);
            UiElements.Place(iconGround.gameObject, 10, 8, 22, 22);
            row.Icon = UiElements.Image(iconGround.transform, "ItemIcon", Color.white, false);
            UiElements.Stretch(row.Icon.gameObject);
            row.Icon.preserveAspect = true; row.Icon.enabled = false;
            iconGround.raycastTarget = true;
            iconGround.gameObject.AddComponent<ProductionStorageRowDrag>().Bind(owner, () => row.Id, () => row.Epoch,
                () => body.activeInHierarchy && !popupOwned && !FiltersOpen, row.Icon, crateClicks.Cancel);
            row.Label = Label(row.Face.transform, "Item", "", 40, 0, 230, 38, 13, ink);
            row.Label.overflowMode = TextOverflowModes.Ellipsis;
            row.State = WorkroomPanelSkin.Tag(row.Face.transform, "State", "", font, WorkroomPanelSkin.TagKind.Pending);
            UiElements.Place(row.State, 274, 9, 52, 20);
            row.Count = Label(row.Face.transform, "Count", "", 334, 0, 34, 38, 12, Ink(.7f), TextAlignmentOptions.MidlineRight);
            row.Value = Label(row.Face.transform, "SingleValue", "", 376, 0, 64, 38, 13, ink, TextAlignmentOptions.MidlineRight);
            row.Button = Button(row.Face.transform, "Take", WorkroomStorage.Text("take"), 11.5f,
                () => { owner.Placement.Take(row.Id, inRoom, row.Epoch); Update(); });
            UiElements.Place(row.Button, 448, 7, 56, 24);
            row.Take = row.Button.GetComponent<Button>();
            row.Compatible = WorkroomCandidateHighlight.Frame(row.Face.transform, "Compatible");
            row.Compatible.SetActive(false);
        }
        empty = Label(body.transform, "EmptyStorage", "", 16, 150, 508, 190, 12, Ink(.35f), TextAlignmentOptions.Midline);
        summary = Label(body.transform, "Summary", "", 16, 346, 320, 18, 12, Ink(.5f));
        summary.richText = true;
        page = Label(body.transform, "Page", "", 444, 344, 48, 24, 11, Ink(.5f), TextAlignmentOptions.Midline);
        var up = Button(body.transform, "Previous", "↑", 11.5f,
            () => offset = Math.Max(0, offset-rows.Length));
        var down = Button(body.transform, "Next", "↓", 11.5f,
            () => offset += rows.Length);
        previous = up.GetComponent<Button>(); next = down.GetComponent<Button>();
        UiElements.Place(up, 414, 344, 26, 24); UiElements.Place(down, 496, 344, 26, 24);
        filterLayer.transform.SetAsLastSibling();
        filterLayer.SetActive(false);
        preview = new WorkroomDragPreview(canvas.transform, "StorageDragPreview", "ItemIcon", false);
        body.SetActive(false);
    }

    internal void Open(bool room)
    {
        if (!body.activeSelf) information.Reopen();
        uiState.ActiveStorage = this;
        Cancel(); inRoom = room; renderedOffset = -1; StyleWindow(); body.SetActive(true); Update();
#if FORMAL_R04
        if (!room) StartingGiftClaims.TryClaim(owner);
#endif
    }

    private static void Typography(TextMeshProUGUI label, float size, Color color,
        TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft)
    {
        // The shared text factory enlarges and bolds other windows. This design
        // uses explicit TMP sizes, including labels made by the button factory.
        label.enableAutoSizing = false; label.fontSize = size; label.fontStyle = FontStyles.Normal;
        label.enableWordWrapping = false; label.richText = false;
        label.color = color; label.alignment = alignment;
    }

    private TextMeshProUGUI Label(Transform parent, string name, string text,
        float x, float y, float width, float height, float size, Color color,
        TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft)
    {
        var label = UiElements.Text(parent, name, text, font, size);
        Typography(label, size, color, alignment);
        UiElements.Place(label.gameObject, x, y, width, height);
        return label;
    }

    private GameObject Button(Transform parent, string name, string text, float size, Action click,
        WorkroomPanelSkin.SkinStyle style = WorkroomPanelSkin.SkinStyle.Ghost)
    {
        var button = WorkroomPanelSkin.Button(canvas, parent, name, text, font, size, click, style: style);
        var label = button.GetComponentInChildren<TextMeshProUGUI>();
        Typography(label, size, label.color, TextAlignmentOptions.Midline);
        return button;
    }

    private static void RoundButton(GameObject button, int radius)
    {
        UiSurfaceAssets.Fill(button.GetComponent<Image>(),radius);
        UiSurfaceAssets.Outline(button.transform.Find("RoundedFrame").GetComponent<Image>(),radius);
    }

    private void StyleWindow()
    {
        // WorkroomPanels owns these objects and restores their old positions
        // before every Open; keep the adaptation local to the storage view.
        face.GetComponent<Image>().color = new Color(.110f,.149f,.133f,1);
        face.transform.Find("OperationSurface").gameObject.SetActive(false);
        var header = face.transform.Find("Header").gameObject;
        header.GetComponent<Image>().color = new Color(.133f,.188f,.165f,1);
        UiElements.Place(header, 0, 0, Width, 34);
        var title = face.transform.Find("Title").GetComponent<TextMeshProUGUI>();
        Typography(title, 17, ink); title.fontStyle = FontStyles.Bold;
        title.text = LanguageText.Get("workroom.layout.storage");
        UiElements.Place(title.gameObject, 16, 6, 260, 22);
        var context = face.transform.Find("Context").GetComponent<TextMeshProUGUI>();
        Typography(context, 10.5f, Ink(.5f), TextAlignmentOptions.MidlineRight);
        context.text = LanguageText.Get(inRoom ? "workroom.layout.context.room" : "workroom.layout.context.shop");
        UiElements.Place(context.gameObject, 344, 8, 132, 22);
        var footer = face.transform.Find("CloseHint").GetComponent<TextMeshProUGUI>();
        Typography(footer, 11, Ink(.35f), TextAlignmentOptions.Midline);
        footer.text = WorkroomStorage.Text("window_hint");
        UiElements.Place(footer.gameObject, 16, 376, 508, 15);
        var close = face.transform.Find("Close").gameObject;
        UiElements.Place(close, 484, 8, 40, 22);
        Typography(close.GetComponentInChildren<TextMeshProUGUI>(), 10.5f, Ink(.7f), TextAlignmentOptions.Midline);
    }

    internal void Close()
    {
        CloseFilters(); Blur(); Cancel(); information.Clear(); body.SetActive(false);
        // Keep the dismissal's release out of controls exposed by the closed box.
        popupOwned = true; popupNeutralFrames = 0;
    }
    internal bool CanDismissOutside
    {
        get { SampleInput(); return !FiltersOpen && !popupOwned; }
    }
    internal static bool AllowsControl(WorkroomUiState uiState, GameObject control)
    {
        var current = uiState.ActiveStorage;
        if (current == null || !UiElements.Alive(current.body)) return true;
        current.SampleInput();
        if (!current.body.activeInHierarchy) return !current.popupOwned;
        if (!UiElements.Alive(control)) return false;
        if (control.transform.IsChildOf(current.face.transform))
            return !current.FiltersOpen || control.transform.IsChildOf(current.filterPopup.transform);
        if (current.FiltersOpen || current.popupOwned) return false;
        // A non-modal box cannot own a sibling workbench brought in front of it.
        // Keep the filter modal and the dismissal release guard intact.
        var branch = control.transform;
        var parent = current.face.transform.parent;
        while (branch != null && branch.parent != parent) branch = branch.parent;
        return branch != null && branch.GetSiblingIndex() > current.face.transform.GetSiblingIndex();
    }
    internal void EnsureOverlay(LetterboxCanvasBatch? batch = null) => information.EnsureOverlay(batch);
    internal void Release()
    {
        if (ReferenceEquals(uiState.ActiveStorage, this)) uiState.ActiveStorage = null;
        keyboardOwned = popupOwned = false;
        var cleanup = new OwnedUiCleanup();
        cleanup.Run("storage.filters", () => OwnedUiCleanup.Deactivate(filterLayer));
        cleanup.Run("storage.search", () =>
        {
            if (!OwnedUiCleanup.IsAlive(search)) return;
            ReadQuery(true);
            search.DeactivateInputField();
            var events = EventSystem.current;
            if (OwnedUiCleanup.IsAlive(events) && events.currentSelectedGameObject != null &&
                events.currentSelectedGameObject.ReferenceKey() == search.gameObject.ReferenceKey()) events.SetSelectedGameObject(null);
        });
        cleanup.Run("storage.drag", Cancel);
        cleanup.Run("storage.information", information.Dispose);
        cleanup.ThrowIfFailed();
    }
    internal bool OwnsTextInput
    {
        get { SampleInput(); return keyboardOwned || popupOwned; }
    }
    internal bool FiltersOpen => UiElements.Alive(body) && body.activeInHierarchy &&
        UiElements.Alive(filterLayer) && filterLayer.activeSelf;
    private bool Focused => UiElements.Alive(body) && body.activeInHierarchy && UiElements.Alive(search) && search.isFocused;
    internal bool Composing => Focused && Input.compositionString.Length > 0;

    // Keep the final key-up out of native hotkeys; never disable EventSystem
    // navigation here, since the TMP input field needs its update-selected event.
    private void SampleInput()
    {
        if (FiltersOpen) { popupOwned = true; popupNeutralFrames = 0; }
        if (popupFrame != Time.frameCount)
        {
            popupFrame = Time.frameCount;
            if (popupOwned && !FiltersOpen)
            {
                var neutral = !Input.anyKey && Input.compositionString.Length == 0;
                for (var i = 0; i < 7; i++) neutral &= !Input.GetMouseButton(i) && !Input.GetMouseButtonDown(i) && !Input.GetMouseButtonUp(i);
                popupNeutralFrames = neutral ? popupNeutralFrames + 1 : 0;
                if (popupNeutralFrames >= 2) popupOwned = false;
            }
        }
        if (Focused) { keyboardOwned = true; inputNeutralFrames = 0; }
        if (inputFrame == Time.frameCount) return;
        inputFrame = Time.frameCount;
        if (!keyboardOwned || Focused) return;
        inputNeutralFrames = Input.anyKey || Input.compositionString.Length > 0 ? 0 : inputNeutralFrames + 1;
        if (inputNeutralFrames >= 2) keyboardOwned = false;
    }

    internal void UpdateInput(bool allowFocus)
    {
        SampleInput();
        if (!body.activeInHierarchy) return;
        if (Input.GetMouseButtonDown(0) && (!allowFocus || !RectTransformUtility.RectangleContainsScreenPoint(
                UiElements.Rect(search.gameObject), Input.mousePosition, null))) Blur();
        UpdateCrateClicks(allowFocus);
        search.interactable = allowFocus && !FiltersOpen;
        filterButton.interactable = allowFocus && !(global::ItemMouseDragHandler.current?.Native().isDragging ?? false);
        foreach (var chip in chipButtons) chip.interactable = filterButton.interactable;
    }

    private void UpdateCrateClicks(bool allowed)
    {
        if (!allowed || FiltersOpen || popupOwned || Input.GetKeyDown(KeyCode.Escape))
        { crateClicks.Cancel(); return; }
        Vector2 point = Input.mousePosition;
        if (crateClicks.Pending)
            crateClicks.Move(point, Math.Max(1, EventSystem.current?.pixelDragThreshold ?? 5));
        var down = Input.GetMouseButtonDown(0);
        var up = Input.GetMouseButtonUp(0);
        if (!down && !(up && crateClicks.Pending))
        {
            if (crateClicks.Pending && !Input.GetMouseButton(0)) crateClicks.Cancel();
            return;
        }
        var target = UiPointer.Target();
        var row = target != null && target.transform.IsChildOf(face.transform) ? rows.FirstOrDefault(entry =>
            entry.Face.activeInHierarchy && RectTransformUtility.RectangleContainsScreenPoint(UiElements.Rect(entry.Face), point, null) &&
            !RectTransformUtility.RectangleContainsScreenPoint(UiElements.Rect(entry.Button), point, null)) : null;
        var generation = owner.Storage.State.Epoch;
        var crate = row != null && row.Epoch == generation ? owner.Storage.State.Find(row.Id) : null;
        if (crate?.Item.Identifier is not (ProductionMaterialCrate.Id or GalleryCatalog.BoxId))
        { crateClicks.Cancel(); return; }
        if (down) crateClicks.Press(crate.Id, generation, point);
        if (!up) return;
        var interval = ItemMouseDoubleClickHandler.current?.doubleclickTimeThresholdSeconds ?? .3f;
        if (!crateClicks.Release(crate.Id, generation, Time.unscaledTime, interval)) return;
        if (crate.Item.Identifier == GalleryCatalog.BoxId) GalleryUnboxing.Open(owner, crate.Id, generation);
        else ProductionMaterialCrate.Open(owner, crate.Id);
    }

    internal void Blur()
    {
        if (!UiElements.Alive(search)) return;
        ReadQuery(true);
        if (Focused) { keyboardOwned = true; inputNeutralFrames = 0; }
        search.DeactivateInputField();
        var events = EventSystem.current;
        if (UiElements.Alive(events) && events.currentSelectedGameObject != null &&
            events.currentSelectedGameObject.ReferenceKey() == search.gameObject.ReferenceKey()) events.SetSelectedGameObject(null);
    }

    private TMP_InputField MakeSearch(TMP_FontAsset font, out TextMeshProUGUI placeholder)
    {
        var background = UiElements.Image(body.transform, "Search", new Color(.086f,.125f,.110f,1), true);
        UiSurfaceAssets.Fill(background, 6);
        background.gameObject.SetActive(false);
        UiElements.Place(background.gameObject, 16, 58, 300, 30);
        var edge = UiElements.Image(background.transform, "SearchEdge", new Color(.200f,.259f,.227f,1), false);
        UiSurfaceAssets.Outline(edge, 6);
        UiElements.Stretch(edge.gameObject);
        var viewport = UiElements.New("TextViewport", background.transform);
        UiElements.Place(viewport, 8, 2, 284, 26);
        viewport.AddComponent<RectMask2D>();
        var text = UiElements.Text(viewport.transform, "Text", "", font, 13, true);
        Typography(text, 13, ink);
        UiElements.Stretch(text.gameObject);
        placeholder = UiElements.Text(viewport.transform, "Placeholder", WorkroomStorage.Text("search_hint"), font, 12.5f, true);
        Typography(placeholder, 12.5f, Ink(.35f));
        UiElements.Stretch(placeholder.gameObject);
        var input = background.gameObject.AddComponent<TMP_InputField>();
        input.targetGraphic = background;
        input.textViewport = UiElements.Rect(viewport);
        input.textComponent = text; input.placeholder = placeholder; input.fontAsset = font;
        input.pointSize = 13;
        input.lineType = TMP_InputField.LineType.SingleLine;
        input.contentType = TMP_InputField.ContentType.Standard;
        input.characterLimit = 120; input.richText = false;
        input.restoreOriginalTextOnEscape = false;
        input.navigation = new Navigation { mode = Navigation.Mode.None };
        input.transition = Selectable.Transition.None;
        input.customCaretColor = true; input.caretColor = new Color(.96f,.94f,.80f,1);
        input.selectionColor = new Color(.48f,.59f,.35f,.65f);
        input.text = "";
        var submit = context.Bind(() => ReadQuery(true));
        input.onSubmit.AddListener(NativeGameAccess.Action<string>((Action<string>)(_ => submit())));
        background.gameObject.SetActive(true);
        return input;
    }

    private static string CategoryName(string key) => WorkroomStorage.Text("category." + key);
    private static string TypeName(string key) => WorkroomStorage.Text("type." + key);
    internal static string FontText
    {
        get
        {
            var value = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_-. /×";
            foreach (var key in categories) value += CategoryName(key);
            foreach (var key in conditions) value += WorkroomStorage.Text("condition." + key);
            foreach (var key in types) value += TypeName(key);
            foreach (var key in assemblies) value += WorkroomStorage.Text("assembly." + key);
            return value + WorkroomStorage.Text("search_hint") + WorkroomStorage.Text("clear_filters") + WorkroomStorage.Text("filters") +
                WorkroomStorage.Text("current_filters", CategoryName("all"), WorkroomStorage.Text("condition.all"), TypeName("all")) +
                WorkroomStorage.Text("no_matches") + WorkroomStorage.Text("unsupported_item") +
                WorkroomStorage.Text("category_all") + WorkroomStorage.Text("assembly_all") + WorkroomStorage.Text("delivery_pending") + WorkroomStorage.Text("page", 0, 0) +
                string.Join("", Array.ConvertAll(headingKeys, key => WorkroomStorage.Text(key))) +
                WorkroomStorage.Text("group_summary", 0, 0, 0, 0, 0);
        }
    }
    private void ChangedFilter()
    {
        offset = 0; filterDirty = true; information.Clear();
        // A late Blur/Release from the old view must not overwrite the next save's filters.
        if (filterEpoch == owner.Storage.State.Epoch)
            uiState.SavedFilters = (owner.Storage.State, filterEpoch, query, category, condition, type, assembly);
    }
    private void ClearFilters()
    {
        search.text = query = pendingQuery = ""; category = condition = type = assembly = "all"; queryDue = 0; ChangedFilter();
    }
    private void ReadQuery(bool immediate = false)
    {
        var value = (search.text ?? "").Trim();
        if (pendingQuery != value)
        {
            pendingQuery = value;
            queryDue = NativeGameAccess.Clock + 150;
        }
        if (query == pendingQuery || (!immediate && (Composing || NativeGameAccess.Clock < queryDue))) return;
        query = pendingQuery;
        // Free text is allowed to contain glyphs outside the game's font. Let
        // TMP show its fallback glyph rather than reset the whole workroom.
        font.TryAddCharacters(value, out string _, true);
        ChangedFilter();
    }
    private void SelectFilter(int group, string key)
    {
        if (group == 0) category = key;
        else if (group == 1) condition = key;
        else if (group == 2) type = key;
        else if (group == 3) assembly = key;
        ReadQuery(true); ChangedFilter();
        if (filterGroup >= 0) CloseFilters();
        Update();
    }
    private void LayoutFilters(int group)
    {
        filterGroup = group;
        var all = group < 0;
        // Category choices use a compact grid; the other chips use a short menu.
        var columns = all ? 6 : group == 0 ? 3 : 1;
        var count = group == 0 ? categories.Length : group == 1 ? conditions.Length : group == 2 ? types.Length : assemblies.Length;
        var width = all ? 508 : group == 0 ? 262 : 130;
        var conditionTop = 10 + ((categories.Length + 5) / 6) * 32;
        var typeTop = conditionTop + 36;
        var assemblyTop = typeTop + 36;
        var clearTop = assemblyTop + 40;
        var height = all ? clearTop + 32 : 20 + ((count + columns - 1) / columns) * 32 - 4;
        UiElements.Place(filterPopup, all ? 16 : 16 + group * 94, all ? 120 : 124, width, height);
        clearFilters.SetActive(all);
        foreach (var heading in filterHeadings) heading.SetActive(all);
        if (all)
        {
            UiElements.Place(filterHeadings[0], 10, 8, 86, 26);
            UiElements.Place(filterHeadings[1], 10, conditionTop, 86, 26);
            UiElements.Place(filterHeadings[2], 10, typeTop, 86, 26);
            UiElements.Place(filterHeadings[3], 10, assemblyTop, 86, 26);
            UiElements.Place(clearFilters, 370, clearTop, 126, 26);
        }
        LayoutFilterChoices(categoryButtons, all || group == 0, columns, 10, all ? 63 : 78, all ? 100 : 10);
        LayoutFilterChoices(conditionButtons, all || group == 1, all ? 6 : 1, all ? conditionTop : 10, all ? 106 : 110, all ? 100 : 10);
        LayoutFilterChoices(typeButtons, all || group == 2, all ? 6 : 1, all ? typeTop : 10, all ? 106 : 110, all ? 100 : 10);
        LayoutFilterChoices(assemblyButtons, all || group == 3, all ? 6 : 1, all ? assemblyTop : 10, all ? 106 : 110, all ? 100 : 10);
    }
    private static void LayoutFilterChoices(GameObject[] choices, bool visible, int columns, int top, int width, int left = 10)
    {
        for (var i = 0; i < choices.Length; i++)
        {
            choices[i].SetActive(visible);
            if (visible) UiElements.Place(choices[i], left + i % columns * (width + 4),
                top + i / columns * 32, width, 28);
        }
    }
    private void OpenFilters() => OpenFilters(-1);
    private void OpenFilters(int group)
    {
        if (FiltersOpen || !filterButton.interactable) return;
        Blur(); information.Clear(); Cancel();
        LayoutFilters(group);
        filterLayer.SetActive(true);
        face.transform.SetAsLastSibling();
        popupOwned = true; popupNeutralFrames = 0;
        Update();
    }
    internal bool CloseFilters()
    {
        if (!FiltersOpen) return false;
        filterLayer.SetActive(false);
        popupOwned = true; popupNeutralFrames = 0;
        return true;
    }
    internal void UpdateInformation(bool allowed)
    {
        WorkroomStorageState.Record? record = null;
        if (allowed && !FiltersOpen && !Input.GetMouseButton(0))
            foreach (var row in rows)
                if (row.Face.activeInHierarchy && RectTransformUtility.RectangleContainsScreenPoint(UiElements.Rect(row.Face), Input.mousePosition, null))
                { record = owner.Storage.State.Find(row.Id); break; }
        information.Update(record);
    }

    internal bool Hit(Vector2 point)
    {
        if (!body.activeInHierarchy || popupOwned) return false;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(UiElements.Rect(face), point, null, out var local)) return false;
        return UiElements.Rect(face).rect.Contains(local) && local.y <= -40;
    }

    internal void Update()
    {
        if (!inRoom) preview.Hide();
        if (!body.activeInHierarchy) return;
        var state = owner.Storage.State;
        var newLocale = LanguageText.LocaleCode;
        if (filterEpoch != state.Epoch)
        {
            CloseFilters(); Blur();
            filterEpoch = state.Epoch;
            if (!ReferenceEquals(uiState.SavedFilters.State, state) || uiState.SavedFilters.Epoch != filterEpoch)
                uiState.SavedFilters = (state, filterEpoch, "", "all", "all", "all", "all");
            search.text = query = pendingQuery = uiState.SavedFilters.Query;
            category = uiState.SavedFilters.Category; condition = uiState.SavedFilters.Condition; type = uiState.SavedFilters.Type;
            assembly = uiState.SavedFilters.Assembly;
            queryDue = 0;
            font.TryAddCharacters(query, out string _, true);
            ChangedFilter();
        }
        ReadQuery(!Composing && OwnsTextInput && (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)));
        var catalogChanged = revision != state.CatalogRevision || epoch != state.Epoch;
        var changed = catalogChanged || locale != newLocale;
        if (changed)
        {
            if (locale != newLocale) StyleWindow();
            if (catalogChanged || locale != newLocale)
            {
                catalog = catalogIndex.Update(state.Items);
                totalCount = 0;
                foreach (var group in catalog) totalCount += group.Count;
            }
            revision = state.CatalogRevision; epoch = state.Epoch; locale = newLocale;
            hint.text = WorkroomStorage.Text("hint"); collectLabel.text = WorkroomStorage.Text("collect");
            searchHint.text = WorkroomStorage.Text("search_hint"); clearLabel.text = WorkroomStorage.Text("clear_filters");
            filterLabel.text = WorkroomStorage.Text("filters");
            for (var i = 0; i < headings.Length; i++) headings[i].text = WorkroomStorage.Text(headingKeys[i]);
            for (var i = 0; i < categories.Length; i++) categoryLabels[i].text = CategoryName(categories[i]);
            for (var i = 0; i < conditions.Length; i++) conditionLabels[i].text = WorkroomStorage.Text("condition." + conditions[i]);
            for (var i = 0; i < types.Length; i++) typeLabels[i].text = TypeName(types[i]);
            for (var i = 0; i < assemblies.Length; i++) assemblyLabels[i].text = WorkroomStorage.Text("assembly." + assemblies[i]);
        }
        var redraw = changed || filterDirty;
        if (redraw)
        {
            matchingCount = WorkroomStorageCatalog.Query(catalog, items, query, category, condition, type, assembly);
            for (var i = 0; i < categories.Length; i++) WorkroomPanelSkin.Selected(categoryButtons[i], category == categories[i]);
            for (var i = 0; i < conditions.Length; i++) WorkroomPanelSkin.Selected(conditionButtons[i], condition == conditions[i]);
            for (var i = 0; i < types.Length; i++) WorkroomPanelSkin.Selected(typeButtons[i], type == types[i]);
            for (var i = 0; i < assemblies.Length; i++) WorkroomPanelSkin.Selected(assemblyButtons[i], assembly == assemblies[i]);
            chipLabels[0].text = category == "all" ? WorkroomStorage.Text("category_all") : CategoryName(category);
            chipLabels[1].text = WorkroomStorage.Text("condition." + condition);
            chipLabels[2].text = TypeName(type);
            chipLabels[3].text = WorkroomStorage.Text(assembly == "all" ? "assembly_all" : "assembly." + assembly);
            WorkroomPanelSkin.Selected(filterChips[0], category != "all");
            WorkroomPanelSkin.Selected(filterChips[1], condition != "all");
            WorkroomPanelSkin.Selected(filterChips[2], type != "all");
            WorkroomPanelSkin.Selected(filterChips[3], assembly != "all");
            WorkroomPanelSkin.Selected(filterButton.gameObject, category != "all" || condition != "all" || type != "all" || assembly != "all");
            filterDirty = false;
        }
        if (Hit(Input.mousePosition) && Input.mouseScrollDelta.y != 0)
            offset -= Math.Sign(Input.mouseScrollDelta.y);
        var window = WorkroomQueryWindow.Scrolling(items.Count, rows.Length, offset);
        offset = window.Offset;
        if (redraw || renderedOffset != offset || highlightedRevision != uiState.Highlight.Revision)
        {
            highlightedRevision = uiState.Highlight.Revision;
            renderedOffset = offset;
            var dynamicText = "";
            for (var i = offset; i < window.End; i++) dynamicText += items[i].Representative.Item.DisplayName;
            UiFonts.Require((dynamicText) + (dynamicText));
            for (var i = 0; i < rows.Length; i++)
            {
                var row = rows[i]; var index = offset+i;
                row.Face.SetActive(index < items.Count);
                if (index >= items.Count) continue;
                var group = items[index]; var item = group.Representative; row.Id = item.Id; row.Epoch = state.Epoch;
                // Name is already normalized (including any applicable tier and
                // broken suffix). It remains plain text, so names cannot inject TMP tags.
                row.Label.text = item.Item.DisplayName;
                row.Count.text = group.Count.ToString();
                row.Value.text = item.Item.Value.ToString("N0");
                var pending = item.Place != "box";
                WorkroomPanelSkin.SetTag(row.State, pending ? WorkroomStorage.Text("delivery_pending") :
                    WorkroomStorage.Text(item.Item.Broken ? "condition.broken" : "condition.intact"),
                    pending ? WorkroomPanelSkin.TagKind.Pending : item.Item.Broken ? WorkroomPanelSkin.TagKind.Bad : WorkroomPanelSkin.TagKind.Ok);
                SetIcon(row.Icon, item.Item);
                row.Compatible.SetActive(item.Place == "box" && uiState.Highlight.Matches(item.Item));
                row.Button.GetComponentInChildren<TextMeshProUGUI>().text = WorkroomStorage.Text("take");
            }
            empty.gameObject.SetActive(items.Count == 0);
            empty.text = WorkroomStorage.Text(totalCount == 0 ? "empty" : "no_matches");
            static string Number(int value) => "<color=#EEEADD>" + value + "</color>";
            summary.text = WorkroomStorage.Text("group_summary", Number(totalCount), Number(matchingCount), Number(items.Count),
                Number(window.First), Number(window.End));
            // The last window is clamped to show five rows, so its starting
            // offset need not be divisible by five. Count pages by its last row.
            var multipage = window.Pages > 1;
            previous.gameObject.SetActive(multipage);
            next.gameObject.SetActive(multipage);
            page.gameObject.SetActive(multipage);
            page.text = WorkroomStorage.Text("page", window.Page, window.Pages);
        }
        for (var i = 0; i < rows.Length && offset + i < items.Count; i++)
            rows[i].Take.interactable = !popupOwned && state.Ready && items[offset+i].CanTake && !owner.Storage.Busy && !owner.Storage.CandidateCleanupPending;
        collect.interactable = !popupOwned && state.Ready && !owner.Storage.Busy && !owner.Storage.CandidateCleanupPending && owner.CanCollectCurrent(inRoom);
        previous.interactable = !popupOwned && offset > 0;
        next.interactable = !popupOwned && offset + rows.Length < items.Count;
        // All operation feedback is owned by the shared top notice.
    }

    private static void SetIcon(Image image, WorkroomItemCodec.Snapshot item)
    {
        var sprite = WorkroomInventoryUi.Icon(item);
        var unknown = global::RenderHandler.unknownSprite;
        if (!UiElements.Alive(sprite) || UiElements.Alive(unknown) && sprite!.ReferenceKey() == unknown.ReferenceKey())
        { image.sprite = null; image.enabled = false; return; }
        image.sprite = sprite; image.enabled = true;
        if (UiElements.Alive(sprite!.texture)) sprite.texture.filterMode = FilterMode.Point;
    }

    internal void Cancel() { crateClicks.Cancel(); preview?.Hide(); }

}
