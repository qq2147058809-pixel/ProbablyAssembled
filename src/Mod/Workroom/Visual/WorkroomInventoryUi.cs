using System;
using PCExpansion.Presentation.Workroom;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PCExpansion;

/// <summary>仿原版网格；只移动保管记录，不创建隐藏原版库存或副本。</summary>
internal sealed partial class WorkroomInventoryUi
{
    internal static string DragCue(IEnumerable<string> identifiers, bool dropping)
    {
        // A selected group plays once; machine bodies retain their native
        // mechanical handling sound even when moved with smaller components.
        foreach (var identifier in identifiers)
            if (ComponentCatalog.IsDedicatedMachine(identifier) || ComponentCatalog.Find(identifier)?.Owner.IsCase == true)
                return dropping ? "metal_drop" : "metal_drag";
        return dropping ? "drop" : "pickup";
    }
    private const float Cell = 17;
    private const float GridLeft = 373, GridTop = 489;
    private const float GridRimWidth = 3;
    private static readonly Color GridBackground = new(142f/255f, 155f/255f, 139f/255f, 1f);
    private static readonly Color GridLine = new(.33f, .39f, .35f, .62f);
    private static readonly Color GridRim = new(.15f, .17f, .21f, 1f);
    private static readonly WorkroomPanels.Kind[] Workbenches =
        { WorkroomPanels.Kind.Components, WorkroomPanels.Kind.Motherboard, WorkroomPanels.Kind.Case };
    private sealed class ItemView
    {
        internal GameObject Root = null!;
        internal Image Icon = null!;
        internal TextMeshProUGUI Count = null!;
        internal GameObject Selection = null!;
        internal GameObject Compatible = null!;
    }
    private sealed class GroupView
    {
        internal GameObject Root = null!;
        internal Image Icon = null!;
    }
    private GameObject grid, ghostRoot, bandRoot, groupGhostRoot;
    private Canvas canvas;
    private TMP_FontAsset font;
    private Image ghost;
    private readonly Dictionary<string, ItemView> icons = new();
    private readonly WorkroomItemInfo information;
    private bool informationRoomVisible;
    private string? held;
    private string? lastClicked;
    private long clickEpoch, clickRevision;
    private long clickInteraction;
    private float clickedAt;
    private Vector2 clickedPosition;
    private WorkroomItemCodec.Shape? heldShape;
    private int heldOrientation;
    private long epoch, revision = -1;
    private Vector2 pressed;
    private WorkroomViewLayout.DragGrip grip;
    private bool dragging;
    private readonly HashSet<string> selected = new(StringComparer.Ordinal);
    private WorkroomStorage.RoomDrop[]? groupHeld;
    private readonly HashSet<string> bandMatches = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GroupView> groupIcons = new(StringComparer.Ordinal);
    private Vector2 groupPoint;
    private bool groupDragging;
    private long groupSourceRevision = -1, prunedRevision = -1, bandRevision = -1;
    private bool? groupRecyclable;
    private float? groupIconScale;
    private Sprite? groupLeadIcon;
    private Color groupIconColor;
    private Rect bandArea;
    private long groupPreviewRevision = -1, matPreviewRevision = -1;
    private int groupPreviewX, groupPreviewY, matPreviewOrientation;
    private string? matPreviewId;
    private readonly Dictionary<WorkroomPanels.Kind, bool> matPreviewTargets = new();
    private bool groupPreviewFits;
    private long selectionEpoch = -1;
    private bool bandPending, banding;
    private Vector2 bandStart, bandPressed;
    private int escapeFrame = -1;
    private long selectionVersion, paintedVersion = -1, paintedRevision = -1, paintedEpoch = -1;
    private long highlightedRevision = -1;
    private long hoverEpoch = -1, hoverRevision = -1;
    private int hoverX = -1, hoverY = -1;
    private WorkroomStorageState.Record? hoveredRecord;
    internal bool IsDragging => held != null || groupHeld != null || bandPending;
    internal bool HasSelection => selectionEpoch == owner.Storage.State.Epoch && selected.Count > 0;
    internal bool OwnsEscape => IsDragging || HasSelection || SortMenuOpen || escapeFrame == Time.frameCount;
    internal bool OwnsMousePress => grid.activeInHierarchy && (SortInputHeld || IsDragging || GridPoint(Input.mousePosition).HasValue);
    private Camera? CanvasCamera => canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;

    private readonly WorkroomUiContext context;
    private readonly WorkroomDriver owner;
    private readonly WorkroomUiState uiState;
    internal WorkroomInventoryUi(WorkroomDriver owner, Canvas canvas, Transform parent, TMP_FontAsset font)
    {
        information = new WorkroomItemInfo(owner);
        this.owner = owner; uiState = owner.UiState; context = owner.UiContext;
        this.canvas = canvas; this.font = font;
        grid = UiElements.Image(parent, "WorkingInventory", GridBackground, false).gameObject;
        UiElements.Place(grid, GridLeft, GridTop, WorkroomStorageState.Columns*Cell, WorkroomStorageState.Rows*Cell);
        for (var x = 1; x < WorkroomStorageState.Columns; x++)
            UiElements.Place(UiElements.Image(grid.transform, "Column"+x, GridLine, false).gameObject,
                x*Cell, 0, 1, WorkroomStorageState.Rows*Cell);
        for (var y = 1; y < WorkroomStorageState.Rows; y++)
            UiElements.Place(UiElements.Image(grid.transform, "Row"+y, GridLine, false).gameObject,
                0, y*Cell, WorkroomStorageState.Columns*Cell, 1);
        ghostRoot = UiElements.New("InventoryDragPreview", canvas.transform);
        ghostRoot.SetActive(false);
        ghost = UiElements.Image(ghostRoot.transform, "ItemIcon", new Color(1,1,1,.7f), false);
        ghost.preserveAspect = true;
        groupGhostRoot = UiElements.New("InventoryGroupDragPreview", canvas.transform);
        var groupRect = UiElements.Rect(groupGhostRoot);
        groupRect.anchorMin = groupRect.anchorMax = new Vector2(.5f, .5f);
        groupRect.pivot = new Vector2(0, 1);
        groupGhostRoot.SetActive(false);
        bandRoot = UiElements.Image(grid.transform, "SelectionBand", new Color(.28f,.65f,.91f,.30f), false).gameObject;
        bandRoot.SetActive(false);
        var gridWidth = WorkroomStorageState.Columns*Cell;
        var gridHeight = WorkroomStorageState.Rows*Cell;
        PlaceRim(parent, "InventoryRimTop", GridLeft, GridTop, gridWidth, GridRimWidth);
        PlaceRim(parent, "InventoryRimBottom", GridLeft, GridTop+gridHeight-GridRimWidth, gridWidth, GridRimWidth);
        PlaceRim(parent, "InventoryRimLeft", GridLeft, GridTop, GridRimWidth, gridHeight);
        PlaceRim(parent, "InventoryRimRight", GridLeft+gridWidth-GridRimWidth, GridTop, GridRimWidth, gridHeight);
    }

    private static void PlaceRim(Transform parent, string name, float x, float y, float width, float height)
    {
        var rim = UiElements.Image(parent, name, GridRim, false);
        UiElements.Place(rim.gameObject, x, y, width, height);
    }

    internal void Update(bool interactive, WorkroomPanels panels)
    {
        if (!context.IsCurrent) return;
        if (!grid.activeInHierarchy)
        {
            if (informationRoomVisible)
            {
                panels.ClearRoomPreview();
                Cancel();
                informationRoomVisible = false;
            }
            return;
        }
        UpdateVisible(interactive, panels);
        panels.FinishRoomPreviewFrame();
    }

    private void UpdateVisible(bool interactive, WorkroomPanels panels)
    {
        if (!informationRoomVisible)
        {
            // This follows the room Canvas, never transient interaction/hover eligibility.
            information.Reopen();
            informationRoomVisible = true;
        }
        if (epoch != owner.Storage.State.Epoch) Cancel();
        if (revision != owner.Storage.State.Revision || epoch != owner.Storage.State.Epoch) Refresh();
        PruneSelection();
        PaintSelection();
        PaintCompatibility();
        if (panels.OwnsTextInput) { CloseSortMenu(); ResetClicks(); information.Clear(); return; }
        if (!interactive || !owner.Storage.State.Ready) { Cancel(); return; }
        if (UpdateSortMenu()) return;
        var overWindow = panels.HitWindow(Input.mousePosition);
        var point = overWindow ? null : GridPoint(Input.mousePosition);
        var hovered = HoveredRecord(point);
        if (point.HasValue && hovered == null && !IsDragging && !panels.IsDragging &&
            !(ItemMouseDragHandler.current?.Native().isDragging ?? false) && Input.GetMouseButtonDown(1))
        { ShowSortMenu(point.Value); return; }
        if (clickEpoch != owner.Storage.State.Epoch || clickRevision != owner.Storage.State.Revision || clickInteraction != panels.QuickStageToken ||
            Input.GetKeyDown(KeyCode.Escape) || (Input.GetMouseButtonDown(0) && hovered == null)) ResetClicks();
        if (Input.GetKeyDown(KeyCode.Escape) && OwnsEscape)
        { escapeFrame = Time.frameCount; Cancel(); return; }
        information.Update(!IsDragging && !Input.GetMouseButton(0) && !panels.IsDragging
            ? panels.HoveredAssembly(Input.mousePosition) ?? hovered : null);
        if (!IsDragging && !panels.IsDragging && hovered != null &&
            uiState.TryQuickReturn(hovered.Id, owner.Storage.State.Epoch))
        { ResetClicks(); information.Clear(); ClearSelection(owner.Storage.State.Epoch); return; }
        if (bandPending) { UpdateBand(); return; }
        if (groupHeld != null) { UpdateGroup(panels, hovered); return; }
        if (held == null && point.HasValue && hovered == null && Input.GetMouseButtonDown(0) && !panels.IsDragging)
        {
            ClearSelection(owner.Storage.State.Epoch);
            selectionEpoch = owner.Storage.State.Epoch;
            bandStart = point.Value; bandPressed = Input.mousePosition; bandPending = true; banding = false; bandRevision = -1;
            ResetClicks(); information.Clear(); return;
        }
        if (held == null && hovered != null && Input.GetMouseButtonDown(0))
        {
            if (HasSelection && selected.Count > 1 && selected.Contains(hovered.Id) && !panels.IsDragging)
            {
                groupHeld = owner.Storage.State.RoomItems.Where(item => selected.Contains(item.Id))
                    .Select(item => new WorkroomStorage.RoomDrop(item)).ToArray();
                groupSourceRevision = owner.Storage.State.Revision;
                epoch = owner.Storage.State.Epoch; pressed = Input.mousePosition;
                groupPoint = point!.Value; groupDragging = false; information.Clear(); return;
            }
            ClearSelection(owner.Storage.State.Epoch);
            held = hovered.Id; epoch = owner.Storage.State.Epoch; pressed = Input.mousePosition;
            heldShape = hovered.Item.Footprint; heldOrientation = hovered.Item.Orientation;
            var pickup = point!.Value - new Vector2(hovered.X*Cell, hovered.Y*Cell);
            grip = new WorkroomViewLayout.DragGrip(pickup.x, pickup.y);
            dragging = false;
            ghost.sprite = Icon(hovered.Item);
        }
        if (held == null) return;
        var itemHeld = owner.Storage.State.Find(held);
        if (itemHeld?.Place != "room" || epoch != owner.Storage.State.Epoch || Input.GetKeyDown(KeyCode.Escape))
        { Cancel(); return; }
        if (!dragging && ((Vector2)Input.mousePosition-pressed).sqrMagnitude > DragThresholdSquared())
        { dragging = true; owner.RoomAudio.Play(DragCue(new[] { itemHeld.Item.Identifier }, false)); }
        var nativeDrag = ItemMouseDragHandler.current;
        var clockwise = Input.GetKeyDown(nativeDrag == null ? KeyCode.E : nativeDrag.rotateCWKey);
        var counterclockwise = Input.GetKeyDown(nativeDrag == null ? KeyCode.Q : nativeDrag.rotateCCWKey);
        if (clockwise != counterclockwise && Input.GetMouseButton(0))
        {
            var rotated = ItemPose.Rotate(heldShape!.Width, heldShape.Height, heldShape.Cells, clockwise);
            grip = grip.Turn(heldShape.Width, heldShape.Height, Cell);
            heldShape = new WorkroomItemCodec.Shape { Width = rotated.Width, Height = rotated.Height, Cells = rotated.Cells };
            heldOrientation = ItemPose.Turn(heldOrientation, clockwise);
            owner.RoomAudio.Play("rotate");
            dragging = true;
        }
        if (dragging) ResetClicks();
        ghostRoot.SetActive(dragging && UiElements.Alive(ghost.sprite));
        var size = heldShape!;
        var rect = UiElements.Rect(ghostRoot);
        rect.anchorMin = rect.anchorMax = new Vector2(.5f,.5f); rect.pivot = new Vector2(0,1);
        var parent = UiElements.Rect(ghostRoot.transform.parent.gameObject);
        var scale = Mathf.Abs(grid.transform.lossyScale.x / parent.lossyScale.x);
        rect.sizeDelta = new Vector2(size.Width*Cell*scale, size.Height*Cell*scale);
        WorkroomItemSprite.Pose(ghost, heldOrientation, itemHeld.Item.Flipped, rect.sizeDelta);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, Input.mousePosition, CanvasCamera, out var mouseLocal);
        rect.anchoredPosition = mouseLocal - new Vector2(grip.X*scale, -grip.Y*scale);
        // Rotation can leave the pickup point outside the item. At the grid rim
        // its ghost can fit completely even while the pointer is off the mat.
        var dropPoint = point;
        if (!dropPoint.HasValue && dragging && !overWindow && LocalGridPoint(Input.mousePosition) is Vector2 outside &&
            grip.ReachesPastMat(outside.x, outside.y, WorkroomStorageState.Columns * Cell, WorkroomStorageState.Rows * Cell,
                size.Width * Cell, size.Height * Cell))
            dropPoint = outside;
        var (x, y) = dropPoint.HasValue ? grip.Drop(dropPoint.Value.x, dropPoint.Value.y, Cell) : (-1, -1);
        var intoBox = HitBox(panels, Input.mousePosition);
        var onRecycling = panels.HitRecycling(Input.mousePosition);
        var intoRecycling = onRecycling && BatchRecyclingAdapter.Eligible(itemHeld.Item);
        var (assemblySlot, intoAssembly, repair) = panels.ResolveAssembly(Input.mousePosition, itemHeld);
        var workbench = HitWorkbench(panels, Input.mousePosition);
        var onMat = workbench.HasValue;
        var intoMat = onMat && MatFits(held, heldOrientation, workbench!.Value);
        var fits = dropPoint.HasValue && owner.Storage.State.Fits(size, x, y, held);
        ghost.color = intoRecycling || intoBox || intoAssembly || intoMat || fits ? new Color(.65f,1,.65f,.75f) : new Color(1,.5f,.5f,.75f);
        if (panels.PreviewOpen)
        {
            panels.RoomPreview(ghost.sprite, rect.anchoredPosition, rect.sizeDelta, ghost.color,
                heldOrientation, itemHeld.Item.Flipped, dragging);
            ghostRoot.SetActive(false);
        }
        if (Input.GetMouseButtonUp(0))
        {
            var id = held; var generation = epoch; var move = dragging; var orientation = heldOrientation;
            ReleaseHold();
            panels.ClearRoomPreview();
            if (!move)
            {
                if (hovered?.Id == id) Click(id, generation, panels); else ResetClicks();
                return;
            }
            ResetClicks();
            if (ProductionCycleDashboard.TryDropStored(owner, Input.mousePosition, new[] { id }, generation)) return;
            if (onRecycling)
            {
                uiState.MarkConsumed();
                panels.AddRecycling(new[] { id }, generation);
            }
            else if (assemblySlot != null) owner.Placement.Stage(id, assemblySlot, generation, orientation, repair);
            else if (intoBox) owner.Placement.StoreRoom(id, generation, orientation);
            else if (onMat)
            {
                uiState.MarkConsumed();
                panels.StageFromMat(id, generation, orientation, workbench!.Value);
            }
            else if (fits)
            {
                var beforeRevision = owner.Storage.State.Revision;
                owner.Placement.MoveRoom(id, x, y, generation, orientation);
                if (owner.Storage.State.Revision != beforeRevision)
                    owner.RoomAudio.Play(DragCue(new[] { itemHeld.Item.Identifier }, true));
            }
            else owner.Storage.NotifyFrom(owner.RoomAudio, "invalid_position");
        }
        else if (!Input.GetMouseButton(0)) Cancel();
    }

    private bool HitBox(WorkroomPanels panels, Vector2 point) =>
        (panels.StorageOpen && panels.HitStorage(point)) ||
        (!panels.BlocksInput && !panels.HitWindow(point) && InReferenceRect(point, 1065,542,202,143));

    // Click and drag share the scene entrances. A covering window owns its
    // complete area, including incompatible drops and empty body space.
    private WorkroomPanels.Kind? HitWorkbench(WorkroomPanels panels, Vector2 point)
    {
        if (panels.BlocksInput || panels.IsDragging || panels.OwnsTextInput || panels.HitWindow(point)) return null;
        foreach (var kind in Workbenches)
        {
            var area = WorkroomView.WorkbenchRect(kind);
            if (InReferenceRect(point, area.x, area.y, area.width, area.height)) return kind;
        }
        return null;
    }

    private bool MatFits(string id, int orientation, WorkroomPanels.Kind target)
    {
        var state = owner.Storage.State;
        if (!uiState.Ready(epoch) || state.PendingRecords.Count != 0)
        { matPreviewRevision = -1; return false; }
        if (matPreviewId != id || matPreviewRevision != state.Revision || matPreviewOrientation != orientation)
        {
            matPreviewTargets.Clear();
            matPreviewId = id; matPreviewRevision = state.Revision; matPreviewOrientation = orientation;
        }
        if (!matPreviewTargets.TryGetValue(target, out var fits))
        {
            fits = owner.Placement.TryPlan(id, epoch, orientation, WorkroomPanels.PlacementSurfaceFor(target), out _, out _);
            matPreviewTargets.Add(target, fits);
        }
        return fits;
    }

    private bool GroupFits(WorkroomStorage.RoomDrop[] command, int dx, int dy)
    {
        var state = owner.Storage.State;
        if (!uiState.Ready(epoch) || state.PendingRecords.Count != 0)
        { groupPreviewRevision = -1; return false; }
        if (groupPreviewRevision != state.Revision || groupPreviewX != dx || groupPreviewY != dy)
        {
            groupPreviewFits = owner.Placement.CanMoveGroup(command, dx, dy, epoch);
            groupPreviewRevision = state.Revision; groupPreviewX = dx; groupPreviewY = dy;
        }
        return groupPreviewFits;
    }

    private void UpdateGroupIcons(WorkroomStorage.RoomDrop[] command, float scale, Color color)
    {
        if (groupIconScale != scale)
        {
            // Membership and origin are fixed for this drag. Refit the children if the canvas scale changes.
            if (!groupIconScale.HasValue)
                foreach (var preview in groupIcons.Values) preview.Root.SetActive(false);
            foreach (var item in command)
            {
                if (!groupIcons.TryGetValue(item.Id, out var preview))
                {
                    var outer = UiElements.New(item.Id, groupGhostRoot.transform);
                    var image = UiElements.Image(outer.transform, "Icon", color, false);
                    image.preserveAspect = true;
                    preview = new GroupView { Root = outer, Icon = image };
                    groupIcons.Add(item.Id, preview);
                }
                if (!groupIconScale.HasValue) preview.Icon.sprite = ReferenceEquals(item, command[0]) ? groupLeadIcon : Icon(item.Item);
                var size = new Vector2(item.Item.Footprint.Width*Cell*scale, item.Item.Footprint.Height*Cell*scale);
                UiElements.Place(preview.Root, (item.X*Cell-groupPoint.x)*scale,
                    (item.Y*Cell-groupPoint.y)*scale, size.x, size.y);
                WorkroomItemSprite.Pose(preview.Icon, item.Item.Orientation, item.Item.Flipped, size);
                preview.Icon.color = color;
                preview.Root.SetActive(true);
            }
            groupIconScale = scale;
        }
        else if (groupIconColor != color)
            foreach (var item in command) groupIcons[item.Id].Icon.color = color;
        groupIconColor = color;
    }

    private void UpdateGroup(WorkroomPanels panels, WorkroomStorageState.Record? hovered)
    {
        var command = groupHeld!;
        var state = owner.Storage.State;
        var released = Input.GetMouseButtonUp(0);
        if (epoch != state.Epoch || command.Length == 0 ||
            (groupSourceRevision != state.Revision || released) && command.Any(item => !item.Unchanged))
        { ReleaseGroup(); ResetClicks(); owner.Storage.NotifyFrom(owner.RoomAudio, "source_changed"); return; }
        if (groupSourceRevision != state.Revision || released) groupRecyclable = null;
        groupSourceRevision = state.Revision;
        if (!groupDragging && ((Vector2)Input.mousePosition - pressed).sqrMagnitude >= DragThresholdSquared())
        {
            groupDragging = true;
            groupLeadIcon = Icon(command[0].Item);
            owner.RoomAudio.Play(DragCue(command.Select(item => item.Item.Identifier), false));
        }
        var intoBox = HitBox(panels, Input.mousePosition);
        var onRecycling = panels.HitRecycling(Input.mousePosition);
        var intoRecycling = onRecycling && (groupRecyclable ??= command.All(item => BatchRecyclingAdapter.Eligible(item.Item)));
        var point = panels.HitWindow(Input.mousePosition) ? null : GridPoint(Input.mousePosition);
        var dx = point.HasValue ? Mathf.RoundToInt((point.Value.x-groupPoint.x)/Cell) : 0;
        var dy = point.HasValue ? Mathf.RoundToInt((point.Value.y-groupPoint.y)/Cell) : 0;
        var fits = point.HasValue && GroupFits(command, dx, dy);
        var onMat = HitWorkbench(panels, Input.mousePosition).HasValue;
        var color = intoRecycling || intoBox || fits ? new Color(.65f,1,.65f,.75f) : new Color(1,.5f,.5f,.75f);
        if (groupDragging)
        {
            ResetClicks();
            var parent = UiElements.Rect(groupGhostRoot.transform.parent.gameObject);
            var scale = Mathf.Abs(grid.transform.lossyScale.x / parent.lossyScale.x);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, Input.mousePosition, CanvasCamera, out var mouse);
            // Preview follows the pointer continuously; dx/dy snap only the
            // placement check and the final committed formation to the grid.
            var panelPreview = panels.PreviewOpen && !point.HasValue;
            if (!panelPreview)
            {
                UiElements.Rect(groupGhostRoot).anchoredPosition = mouse;
                UpdateGroupIcons(command, scale, color);
                if (groupGhostRoot.transform.GetSiblingIndex() != parent.childCount - 1)
                    groupGhostRoot.transform.SetAsLastSibling();
            }
            if (groupGhostRoot.activeSelf == panelPreview) groupGhostRoot.SetActive(!panelPreview);
            // Keep the complete formation visible over the uncovered room grid.
            // Only use the panel's higher preview while outside that grid.
            if (panelPreview)
            {
                var first = command[0];
                var size = new Vector2(first.Item.Footprint.Width*Cell*scale, first.Item.Footprint.Height*Cell*scale);
                var position = mouse + new Vector2((first.X*Cell-groupPoint.x)*scale, -(first.Y*Cell-groupPoint.y)*scale);
                panels.RoomPreview(groupLeadIcon!, position, size, color, first.Item.Orientation, first.Item.Flipped, true);
            }
        }
        if (released)
        {
            var generation = epoch; var move = groupDragging;
            ReleaseGroup();
            panels.ClearRoomPreview();
            if (!move)
            {
                if (hovered != null && selected.Contains(hovered.Id)) Click(hovered.Id, generation, panels);
                return;
            }
            ResetClicks();
            if (ProductionCycleDashboard.TryDropStored(owner, Input.mousePosition, command.Select(item => item.Id).ToArray(), generation)) return;
            if (intoBox || onMat || point.HasValue || panels.HitWindow(Input.mousePosition)) uiState.MarkConsumed();
            if (onRecycling)
            {
                if (panels.AddRecycling(command.Select(item => item.Id).ToArray(), generation)) ClearSelection(generation);
            }
            else if (intoBox)
            {
                owner.Placement.StoreRoomGroup(command, generation);
                PruneSelection(); PaintSelection();
            }
            else if (onMat)
            {
                owner.Storage.NotifyText(LanguageText.Get("workroom.mat.single"));
                owner.RoomAudio.Play("warning");
            }
            else if (point.HasValue)
            {
                var beforeRevision = owner.Storage.State.Revision;
                if (owner.Placement.MoveGroup(command, dx, dy, generation) &&
                    owner.Storage.State.Revision != beforeRevision)
                    owner.RoomAudio.Play(DragCue(command.Select(item => item.Item.Identifier), true));
                PruneSelection(); PaintSelection();
            }
            else owner.Storage.NotifyFrom(owner.RoomAudio, "invalid_position");
            // No group rotation or automatic repacking. Missed/blocked targets
            // retain every original record; a valid move preserves the selection.
        }
        else if (!Input.GetMouseButton(0)) { ReleaseGroup(); ResetClicks(); }
    }

    private bool InReferenceRect(Vector2 screen, float x, float y, float w, float h)
    {
        var parent = grid.transform.parent.As<RectTransform>();
        if (parent == null) return false;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screen, CanvasCamera, out var local)) return false;
        var bounds = parent.rect;
        var reference = new Vector2(local.x - bounds.xMin, bounds.yMax - local.y);
        return reference.x >= x && reference.x <= x+w && reference.y >= y && reference.y <= y+h;
    }

    private Vector2? GridPoint(Vector2 screen)
    {
        var rect = UiElements.Rect(grid);
        if (!RectTransformUtility.RectangleContainsScreenPoint(rect, screen, CanvasCamera)) return null;
        return LocalGridPoint(screen);
    }

    private Vector2? LocalGridPoint(Vector2 screen)
    {
        var rect = UiElements.Rect(grid);
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, screen, CanvasCamera, out var local)) return null;
        return new Vector2(local.x - rect.rect.xMin, rect.rect.yMax - local.y);
    }

    private static float DragThresholdSquared()
    {
        var threshold = ItemMultiSelectHandler.current?.dragThreshold ?? 4f;
        if (!float.IsFinite(threshold) || threshold <= 0) threshold = 4f;
        return threshold * threshold;
    }

    private void UpdateBand()
    {
        if (selectionEpoch != owner.Storage.State.Epoch || Input.GetKeyDown(KeyCode.Escape))
        { Cancel(); return; }
        var point = LocalGridPoint(Input.mousePosition);
        if (!point.HasValue) { Cancel(); return; }
        if (((Vector2)Input.mousePosition-bandPressed).sqrMagnitude >= DragThresholdSquared()) banding = true;
        if (banding)
        {
            var last = new Vector2(Mathf.Clamp(point.Value.x, 0, WorkroomStorageState.Columns*Cell),
                Mathf.Clamp(point.Value.y, 0, WorkroomStorageState.Rows*Cell));
            var min = Vector2.Min(bandStart, last); var max = Vector2.Max(bandStart, last);
            var area = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            if (UpdateBandSelection(area))
            {
                UiElements.Place(bandRoot, min.x, min.y, max.x-min.x, max.y-min.y);
                bandRoot.transform.SetAsLastSibling(); bandRoot.SetActive(true); PaintSelection();
            }
        }
        if (Input.GetMouseButtonUp(0))
        {
            bandPending = banding = false; bandRoot.SetActive(false);
            Core.Debug($"[工作间框选] selected={selected.Count}; frame={Time.frameCount}");
            PaintSelection(); return;
        }
        if (!Input.GetMouseButton(0)) Cancel();
    }

    private bool UpdateBandSelection(Rect area)
    {
        var state = owner.Storage.State;
        if (bandRevision == state.Revision && bandArea.Equals(area)) return false;
        bandMatches.Clear();
        foreach (var item in state.RoomItems)
            if (BandOverlaps(item, area)) bandMatches.Add(item.Id);
        if (!selected.SetEquals(bandMatches))
        { selected.Clear(); selected.UnionWith(bandMatches); selectionVersion++; }
        bandArea = area;
        bandRevision = state.Revision;
        return true;
    }

    private static bool BandOverlaps(WorkroomStorageState.Record item, Rect area)
    {
        var shape = item.Item.Footprint;
        for (var y = 0; y < shape.Height; y++)
            for (var x = 0; x < shape.Width; x++)
                if (shape.Cells[y*shape.Width+x] != 0 &&
                    area.Overlaps(new Rect((item.X+x)*Cell, (item.Y+y)*Cell, Cell, Cell))) return true;
        return false;
    }

    private void PruneSelection()
    {
        var state = owner.Storage.State;
        if (selectionEpoch != state.Epoch)
        { selected.Clear(); selectionEpoch = state.Epoch; selectionVersion++; }
        else if (prunedRevision == state.Revision) return;
        if (selected.Count > 0 && selected.RemoveWhere(id => owner.Storage.State.Find(id)?.Place != "room") > 0) selectionVersion++;
        prunedRevision = state.Revision;
    }

    internal void ClearSelection(long generation)
    {
        if (generation != owner.Storage.State.Epoch) return;
        selected.Clear(); selectionEpoch = generation; selectionVersion++; PaintSelection();
    }

    private WorkroomStorageState.Record? HoveredRecord(Vector2? point)
    {
        if (!point.HasValue) { hoverEpoch = -1; hoveredRecord = null; return null; }
        var state = owner.Storage.State;
        var x = Mathf.FloorToInt(point.Value.x / Cell); var y = Mathf.FloorToInt(point.Value.y / Cell);
        if (hoverEpoch != state.Epoch || hoverRevision != state.Revision || hoverX != x || hoverY != y)
        {
            hoveredRecord = state.RoomItems.LastOrDefault(item => Hit(item, point.Value));
            hoverEpoch = state.Epoch; hoverRevision = state.Revision; hoverX = x; hoverY = y;
        }
        return hoveredRecord;
    }

    private static bool Hit(WorkroomStorageState.Record item, Vector2 point)
    {
        var x = Mathf.FloorToInt(point.x/Cell)-item.X; var y = Mathf.FloorToInt(point.y/Cell)-item.Y;
        var shape = item.Item.Footprint;
        return x >= 0 && y >= 0 && x < shape.Width && y < shape.Height && shape.Cells[y*shape.Width+x] != 0;
    }

    private void Refresh()
    {
        var items = owner.Storage.State.RoomItems;
        var text = string.Join("", items.Select(item => item.Item.DisplayName));
        UiFonts.Require((text) + (text));
        var ids = items.Select(item => item.Id).ToHashSet();
        foreach (var pair in icons.ToArray())
            if (!ids.Contains(pair.Key)) { UnityEngine.Object.Destroy(pair.Value.Root); icons.Remove(pair.Key); }
        foreach (var pair in groupIcons.ToArray())
            if (!ids.Contains(pair.Key)) { UnityEngine.Object.Destroy(pair.Value.Root); groupIcons.Remove(pair.Key); }
        foreach (var item in items)
        {
            if (!icons.TryGetValue(item.Id, out var view))
            {
                var machine = BatchServiceWorkroomHost.IsMachine(item.Item.Identifier);
                var root = UiElements.Image(grid.transform, item.Id, new Color(.2f,.27f,.29f,.5f), machine).gameObject;
                if (machine)
                {
                    var dropBody = root.AddComponent<MachineDropBody>();
                    dropBody.RecordId = item.Id;
                    dropBody.Identifier = item.Item.Identifier;
                }
                var image = UiElements.Image(root.transform, "ItemIcon", Color.white, false); image.preserveAspect = true;
                var count = UiElements.Text(root.transform, "Quantity", "", font, 12, true);
                UiElements.Place(count.gameObject, 2, 0, 80, 16);
                var selection = UiElements.Image(root.transform, "Selected", new Color(.28f,.65f,.91f,.27f), false).gameObject;
                UiElements.Stretch(selection); selection.SetActive(false);
                var compatible = WorkroomCandidateHighlight.Frame(root.transform, "Compatible"); compatible.SetActive(false);
                view = new ItemView { Root = root, Icon = image, Count = count, Selection = selection, Compatible = compatible }; icons[item.Id] = view;
            }
            UiElements.Place(view.Root, item.X*Cell, item.Y*Cell, item.Item.Footprint.Width*Cell, item.Item.Footprint.Height*Cell);
            view.Icon.sprite = Icon(item.Item);
            WorkroomItemSprite.Pose(view.Icon, item.Item.Orientation, item.Item.Flipped,
                new Vector2(item.Item.Footprint.Width*Cell, item.Item.Footprint.Height*Cell));
            view.Count.text = item.Item.Count > 1 ? item.Item.Count.ToString() : "";
        }
        revision = owner.Storage.State.Revision; epoch = owner.Storage.State.Epoch;
        highlightedRevision = -1;
    }

    private void PaintCompatibility()
    {
        if (highlightedRevision == uiState.Highlight.Revision) return;
        foreach (var record in owner.Storage.State.RoomItems)
            if (icons.TryGetValue(record.Id, out var view))
                view.Compatible.SetActive(uiState.Highlight.Matches(record.Item));
        highlightedRevision = uiState.Highlight.Revision;
    }

    internal static Sprite? Icon(WorkroomItemCodec.Snapshot item)
    {
        try
        {
            // Old collection snapshots can retain the artwork of their pre-repair variant.
            if (CollectionCatalog.Find(item.Identifier) != null) return ItemSprites.Get(item.Identifier);
            if (ItemSprites.IsSpriteKey(item.Sprite)) return ItemSprites.Get(item.Sprite);
            var render = RenderHandler.current;
            if (render == null) return null;
            return string.IsNullOrEmpty(item.Atlas) ? RenderHandler.LoadFromFile(item.Sprite) : RenderHandler.LoadFromAtlas(item.Atlas, item.Sprite);
        }
        catch (Exception ex) { Core.Debug("工作间图标回退：" + ex.Message); return RenderHandler.unknownSprite; }
    }
    private void PaintSelection()
    {
        var state = owner.Storage.State;
        if (paintedVersion == selectionVersion && paintedRevision == state.Revision && paintedEpoch == state.Epoch) return;
        foreach (var pair in icons)
        {
            if (!OwnedUiCleanup.IsAlive(pair.Value.Root)) continue;
            var background = pair.Value.Root.GetComponent<Image>();
            if (!OwnedUiCleanup.IsAlive(background)) continue;
            background.color = HasSelection && selected.Contains(pair.Key)
                ? new Color(.22f,.48f,.64f,.85f) : new Color(.2f,.27f,.29f,.5f);
            OwnedUiCleanup.Deactivate(pair.Value.Selection);
            if (HasSelection && selected.Contains(pair.Key)) pair.Value.Selection.SetActive(true);
        }
        paintedVersion = selectionVersion; paintedRevision = state.Revision; paintedEpoch = state.Epoch;
    }

    internal void Cancel()
    {
        CloseSortMenu();
        ResetGestures(owner.Storage.State.Epoch);
        OwnedUiCleanup.Deactivate(ghostRoot);
        OwnedUiCleanup.Deactivate(groupGhostRoot);
        information.Clear();
        OwnedUiCleanup.Deactivate(bandRoot);
        PaintSelection();
    }

    private void ResetHold()
    {
        held = null; heldShape = null; dragging = false;
        heldOrientation = 0; pressed = Vector2.zero; grip = default;
        matPreviewId = null; matPreviewRevision = -1;
    }

    private void ResetGroup()
    {
        groupHeld = null; groupDragging = false; groupPoint = Vector2.zero;
        groupRecyclable = null; groupIconScale = null; groupLeadIcon = null; groupSourceRevision = groupPreviewRevision = -1;
    }

    private void ReleaseGroup()
    { ResetGroup(); OwnedUiCleanup.Deactivate(groupGhostRoot); }

    private void ResetGestures(long generation)
    {
        ResetHold(); ResetGroup(); ResetClicks();
        bandPending = banding = false;
        bandStart = bandPressed = Vector2.zero;
        if (selected.Count > 0) { selected.Clear(); selectionVersion++; }
        selectionEpoch = generation;
    }

    private void ReleaseHold()
    {
        ResetHold();
        OwnedUiCleanup.Deactivate(ghostRoot);
    }

    private void ResetClicks() => lastClicked = null;

    private void Click(string id, long generation, WorkroomPanels panels)
    {
        var threshold = ItemMouseDoubleClickHandler.current?.doubleclickTimeThresholdSeconds ?? .3f;
        if (!float.IsFinite(threshold) || threshold <= 0) threshold = .3f;
        var now = Time.unscaledTime;
        if (lastClicked == id && clickEpoch == generation && clickRevision == owner.Storage.State.Revision && clickInteraction == panels.QuickStageToken &&
            now >= clickedAt && now-clickedAt <= threshold &&
            ((Vector2)Input.mousePosition-clickedPosition).sqrMagnitude <= 16)
        {
            var firstClickEpoch = clickEpoch;
            ResetClicks(); information.Clear();
            var record = owner.Storage.State.Find(id);
            if (record?.Item.Identifier == PortableLaptop.Id && record.Place == "room") owner.RequestLaptop();
            else if (record?.Item.Identifier == GalleryCatalog.BoxId)
            {
                if (GalleryContent.Enabled) GalleryUnboxing.Open(owner, id, firstClickEpoch);
            }
            else if (record?.Item.Identifier == ProductionMaterialCrate.Id) ProductionMaterialCrate.Open(owner, id);
            else if (record != null && BatchServiceWorkroomHost.IsMachine(record.Item.Identifier))
                BatchServiceWorkroomHost.Open(owner, id);
            else if (!BatchServiceWorkroomHost.TryInstallActive(owner, id)) panels.QuickStage(id, generation);
            return;
        }
        lastClicked = id; clickEpoch = generation; clickRevision = owner.Storage.State.Revision;
        clickInteraction = panels.QuickStageToken;
        clickedAt = now; clickedPosition = Input.mousePosition;
    }

    internal void EnsureOverlay(LetterboxCanvasBatch? batch = null) => information.EnsureOverlay(batch);
    internal void Dispose()
    {
        // The room canvas owns the visuals. Release gestures and cached wrappers
        // without repainting selection or rebuilding an overlay during teardown.
        ResetGestures(-1);
        hoveredRecord = null; hoverEpoch = hoverRevision = -1;
        icons.Clear();
        groupIcons.Clear();
        epoch = revision = paintedVersion = paintedRevision = paintedEpoch = -1;
        escapeFrame = -1;
        clickEpoch = clickRevision = 0; clickedAt = 0; clickedPosition = Vector2.zero;
        var cleanup = new OwnedUiCleanup();
        cleanup.Run("inventory.grid", () => { OwnedUiCleanup.Deactivate(grid); grid = null!; });
        cleanup.Run("inventory.ghost", () =>
        {
            OwnedUiCleanup.Deactivate(ghostRoot); ghostRoot = null!; ghost = null!;
        });
        cleanup.Run("inventory.band", () => { OwnedUiCleanup.Deactivate(bandRoot); bandRoot = null!; });
        cleanup.Run("inventory.group", () => { OwnedUiCleanup.Deactivate(groupGhostRoot); groupGhostRoot = null!; });
        cleanup.Run("inventory.sort", () =>
        {
            if (OwnedUiCleanup.IsAlive(sortLayer)) WorkroomPanelSkin.Forget(canvas);
            OwnedUiCleanup.Deactivate(sortLayer); sortLayer = sortMenu = null;
            sortInputOwned = false; sortInputFrame = -1; sortNeutralFrames = 0;
        });
        cleanup.Run("inventory.information", information.Dispose);
        cleanup.ThrowIfFailed();
        canvas = null!; font = null!;
    }
}
