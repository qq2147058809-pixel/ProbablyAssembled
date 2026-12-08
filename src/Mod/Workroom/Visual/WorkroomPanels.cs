#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Presentation.Workroom;
using PCExpansion.Logic.Workroom;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PCExpansion;

/// <summary>储存箱目录与独立装配窗口；非模态窗口只接管自身区域。</summary>
internal sealed class WorkroomPanels : IDisposable
{
    private readonly WorkroomDriver owner;
    private readonly WorkroomUiState uiState;
    private readonly WorkroomUiContext uiContext;
    internal WorkroomPanels(WorkroomDriver owner)
    {
        this.owner = owner; uiState = owner.UiState; uiContext = owner.UiContext;
    }
    internal enum Kind { Storage, Components, Motherboard, Case }
    internal static PlacementSurface PlacementSurfaceFor(Kind kind) => kind switch {
        Kind.Components => PlacementSurface.Components, Kind.Motherboard => PlacementSurface.Motherboard,
        Kind.Case => PlacementSurface.Case, _ => throw new ArgumentOutOfRangeException(nameof(kind)) };
    private Canvas canvas;
    private GameObject reference, face;
    private TextMeshProUGUI title, context;
    private GameObject header, closeButton, footer;
    private readonly WorkroomPanelState state = new();
    private WorkroomStorageUi storage;
    private WorkroomComponentUi components;
    private WorkroomMachineUi machines;
    private WorkroomRecyclingUi recycling;
    private BatchServicePanel service;
    private Kind kind;
    private bool titleDragging, pointerOwned, placed;
    private int pointerFrame = -1, neutralFrames, escapeFrame = -1;
    private Vector2 pressed, panelStart, storagePosition;
    private bool outsidePressed, roomPanelsActive;
    private Vector2 outsideStart;

    internal bool BlocksInput => state.BlocksInput || service?.Visible == true;
    internal bool Alive => ReferenceEquals(canvas, null) || (UiElements.Alive(canvas) && (machines?.Alive ?? true) && (recycling?.Alive ?? true));
    internal bool StorageOpen => state.IsOpen && kind == Kind.Storage;
    internal bool ComponentsOpen => components?.Open ?? false;
    internal bool MachinesOpen => machines?.Open ?? false;
    internal bool PreviewOpen => service?.Visible == true || StorageOpen || ComponentsOpen || MachinesOpen || (recycling?.Open ?? false);
    internal bool IsDragging => titleDragging || (components?.Dragging ?? false) || (machines?.Dragging ?? false) || (recycling?.Dragging ?? false);
    internal bool OwnsTextInput => (WorkroomAutoFillUi.OwnsInput(uiState) || WorkroomPickerUi.OwnsInput(uiState)) || (storage?.OwnsTextInput ?? false) || (recycling?.OwnsTextInput ?? false);
    private bool HitFace(Vector2 point) => state.IsOpen && UiElements.Alive(face) &&
        RectTransformUtility.RectangleContainsScreenPoint(UiElements.Rect(face), point, null);
    internal bool HitWindow(Vector2 point) => HitFace(point) || (components?.Hit(point) ?? false) || (machines?.Hit(point) ?? false) || (recycling?.Hit(point) ?? false);
    private int FrontGroup(Vector2 point)
    {
        var storageIndex = HitFace(point) ? face.transform.GetSiblingIndex() : -1;
        var componentIndex = components?.SiblingIndex(point) ?? -1;
        var machineIndex = machines?.SiblingIndex(point) ?? -1;
        var recyclingIndex = recycling?.SiblingIndex(point) ?? -1;
        if (recyclingIndex >= 0 && recyclingIndex > storageIndex && recyclingIndex >= componentIndex && recyclingIndex > machineIndex) return 3;
        if (machineIndex > storageIndex && machineIndex > componentIndex) return 2;
        if (componentIndex > storageIndex) return 1;
        return storageIndex >= 0 ? 0 : -1;
    }
    private bool ComponentInFront(Vector2 point) => FrontGroup(point) is 1 or 3;
    // Geometry stays live. Only slot decisions for this drag and logical hit are reused.
    private (WorkroomStorageState.Record Source, WorkroomAssemblyWindow Window, WorkroomAssemblySlotUi Direct,
        long Epoch, long Revision, long Interaction, long Layout, long Generation, IReadOnlyList<ComponentCatalog.Model> Models, bool Ready, bool Repair) hover;
    private readonly Dictionary<WorkroomAssemblySlotUi, string> hoverDecisions = new();

    internal (string Slot, bool Fits, bool Repair) ResolveAssembly(Vector2 point, WorkroomStorageState.Record source)
    {
        var front = WorkroomAutoFillUi.OwnsInput(uiState) || WorkroomPickerUi.OwnsInput(uiState) ? -1 : FrontGroup(point);
        var window = front switch { 1 => components.TopAt(point), 2 => machines.TopAt(point), _ => null };
        var direct = front switch { 1 => components.SlotAt(window, point), 2 => machines.SlotAt(window, point), _ => null };
        if (window == null || direct == null && (!window.HitBody(point) || front == 1 && components.Recycling.Open))
        {
            ResetAssemblyHover();
            return (null, false, false);
        }
        var state = owner.Storage.State;
        var routeBody = front == 1 && (direct == null || direct.Target == WorkroomComponentAssembly.EntryBoard);
        var ready = !routeBody || uiState.Ready(state.Epoch) && !owner.Placement.Pending;
        var repair = window.Picker.RepairSelection;
        var key = (source, window, direct, state.Epoch, state.Revision, uiState.InteractionVersion,
            uiState.SlotLayoutVersion, owner.Placement.Generation, ComponentCatalog.Models, ready, repair);
        if (key != hover)
        {
            hoverDecisions.Clear();
            hover = key;
        }

        var target = direct;
        var fits = direct != null && HoverRefusal(direct).Length == 0;
        if (direct == null)
        {
            var visible = front == 1 ? components.ExposedSlots(window) : machines.ExposedSlots(window);
            foreach (var candidate in visible)
            {
                if (uiState.At(candidate.Slot) != null) continue;
                var refusal = HoverRefusal(candidate);
                if (refusal.Length == 0) { target = candidate; fits = true; break; }
                // Keep an exposed CPU socket as a drop target so Stage can explain a platform mismatch.
                if (refusal == "platform_mismatch") target = candidate;
            }
        }
        uiState.PreviewSlot = fits ? target.Target : null;
        return (target?.Target, fits, repair);
    }

    private string HoverRefusal(WorkroomAssemblySlotUi slot)
    {
        // Returning the previous body to a shop grid depends on its live native locks.
        // Share this result between highlight and ghost for this pointer sample only.
        if (slot.Target == WorkroomComponentAssembly.EntryBoard)
            return owner.Placement.CanRouteBody(hover.Source) ? "" : "incompatible";
        if (hoverDecisions.TryGetValue(slot, out var refusal)) return refusal;
        refusal = owner.Placement.HoverRefusal(slot.Target, hover.Source.Item, hover.Repair);
        hoverDecisions.Add(slot, refusal);
        return refusal;
    }

    private void ResetAssemblyHover()
    {
        hover = default;
        hoverDecisions.Clear();
        uiState.PreviewSlot = null;
    }
    internal WorkroomStorageState.Record HoveredAssembly(Vector2 point) => (WorkroomAutoFillUi.OwnsInput(uiState) || WorkroomPickerUi.OwnsInput(uiState)) ? null : FrontGroup(point) switch
    {
        1 => components.HoveredItem(point),
        2 => machines.HoveredItem(point),
        _ => null
    };
    internal bool QuickStage(string id, long epoch)
    {
        if (WorkroomAutoFillUi.OwnsInput(uiState) || WorkroomPickerUi.OwnsInput(uiState) || IsDragging || OwnsTextInput) return false;
        var storageIndex = StorageOpen ? face.transform.GetSiblingIndex() : -1;
        var componentIndex = components?.TopIndex ?? -1;
        var machineIndex = machines?.TopIndex ?? -1;
        if (storageIndex >= componentIndex && storageIndex >= machineIndex) return false;
        if (machineIndex > componentIndex) return machines.QuickStage(id, epoch);
        if (componentIndex >= 0) return components.QuickStage(id, epoch);
        return false;
    }
    // Inventory click pairs belong to one visible work surface. Layer changes,
    // opening/closing and dragging invalidate a pair even if it later returns.
    internal long QuickStageToken => uiState.InteractionVersion;
    internal bool StageFromMat(string id, long epoch, int orientation, Kind target)
    {
        if (BlocksInput || IsDragging || OwnsTextInput) return false;
        // Prepare the UI before changing custody; a missing font or failed
        // window construction must leave the dragged item in the room.
        if (!UiElements.Alive(canvas)) Build();
        if (!uiContext.IsCurrent) return false;
        WorkroomView.Fit(reference, new Rect(0, 0, Screen.width, Screen.height));
        if (!owner.Placement.TryStage(id, epoch, orientation, PlacementSurfaceFor(target), out var plan, out var failure))
        {
            owner.Storage.NotifyText(LanguageText.Get(failure));
            owner.RoomAudio.Play("warning");
            return false;
        }
        storage.Blur(); storage.CloseFilters();
        canvas.gameObject.SetActive(true);
        if (plan.Target == PlacementDestination.Processing ||
            plan.Target == PlacementDestination.ComponentAssembly)
            components.ShowStaged(plan);
        else machines.ShowStaged(plan.Family, plan.RepairMachine);
        owner.Storage.NotifyText(WorkroomComponentTemplates.Text("placed"));
        owner.RoomAudio.Play(target == Kind.Motherboard ? "motherboard_open" : target == Kind.Case ? "case_open" : "component_open");
        return true;
    }
    internal bool OwnsMousePress
    {
        get { if (service?.Visible == true) return true; SamplePointer(); return pointerOwned || OwnsTextInput || HitWindow(Input.mousePosition); }
    }
    internal bool OwnsScroll => service?.Visible == true || OwnsTextInput || HitWindow(Input.mousePosition) || IsDragging;
    internal bool OwnsEscape => WorkroomPickerUi.OwnsInput(uiState) || WorkroomAutoFillUi.OwnsInput(uiState) || escapeFrame == Time.frameCount ||
        (PreviewOpen && !(global::ItemMouseDragHandler.current?.Native().isDragging ?? false));
    internal bool HitStorage(Vector2 point) => !(WorkroomAutoFillUi.OwnsInput(uiState) || WorkroomPickerUi.OwnsInput(uiState)) && StorageOpen && FrontGroup(point) == 0 && storage.Hit(point);
    internal bool HitRecycling(Vector2 point) => !(WorkroomAutoFillUi.OwnsInput(uiState) || WorkroomPickerUi.OwnsInput(uiState)) && FrontGroup(point) == 3 && recycling.HitDrop(point);
    internal bool AddRecycling(System.Collections.Generic.IReadOnlyList<string> ids, long epoch) => recycling?.Add(ids, epoch) ?? false;
    private WorkroomDragPreview activeRoomPreview;
    private bool previewRequested;

    internal void ClearRoomPreview()
    {
        ResetAssemblyHover();
        activeRoomPreview?.Hide();
        activeRoomPreview = null;
        previewRequested = false;
    }

    internal void FinishRoomPreviewFrame()
    {
        if (!previewRequested && (activeRoomPreview != null || hover.Source != null || uiState.PreviewSlot != null)) ClearRoomPreview();
        previewRequested = false;
    }

    private WorkroomDragPreview PreviewAt(Vector2 point)
    {
        var front = FrontGroup(point);
        if (front == 3) return recycling.Preview;
        if (MachinesOpen && (front == 2 || !ComponentsOpen && front != 0)) return machines.Preview;
        if (ComponentsOpen && front != 0) return components.Preview;
        return StorageOpen ? storage.RoomPreview : null;
    }

    internal void RoomPreview(Sprite sprite, Vector2 position, Vector2 size, Color color,
        int orientation, bool flipped, bool visible)
    {
        if (!visible || WorkroomAutoFillUi.OwnsInput(uiState) || WorkroomPickerUi.OwnsInput(uiState))
        {
            ClearRoomPreview();
            return;
        }
        var next = UiElements.Alive(sprite) ? PreviewAt(Input.mousePosition) : null;
        if (!ReferenceEquals(activeRoomPreview, next))
        {
            activeRoomPreview?.Hide();
            activeRoomPreview = next;
        }
        next?.Show(sprite, position, size, color, orientation, flipped);
        previewRequested = true;
    }

    internal static string Name(Kind kind) => LanguageText.Get("workroom.layout." + kind.ToString().ToLowerInvariant());

    internal void Open(Kind kind, bool inRoom)
    {
        if (BlocksInput) return;
        uiState.InteractionVersion++;
        WorkroomAutoFillUi.CloseActive(uiState);
        WorkroomPickerUi.CloseActive(uiState);
        if (!UiElements.Alive(canvas)) Build();
        if (!uiContext.IsCurrent) return;
        if (kind == Kind.Components)
        {
            if (!inRoom) return;
            var wasOpen = ComponentsOpen;
            storage.Blur();
            storage.CloseFilters();
            canvas.gameObject.SetActive(true);
            components.Show();
            if (!wasOpen) owner.RoomAudio.Play("component_open");
            return;
        }
        if (kind == Kind.Motherboard || kind == Kind.Case)
        {
            if (!inRoom) return;
            var family = kind == Kind.Motherboard ? WorkroomMachineAssembly.Motherboard : WorkroomMachineAssembly.Case;
            var wasOpen = machines.IsOpen(family);
            storage.Blur();
            storage.CloseFilters();
            canvas.gameObject.SetActive(true);
            machines.Show(family);
            if (!wasOpen) owner.RoomAudio.Play(kind == Kind.Motherboard ? "motherboard_open" : "case_open");
            return;
        }
        this.kind = kind;
        outsidePressed = false;
        var storageWasOpen = state.IsOpen;
        const int width = WorkroomStorageUi.Width, height = WorkroomStorageUi.Height;
        UiElements.Place(face, 686, 74, width, height);
        if (placed) UiElements.Rect(face).anchoredPosition = storagePosition;
        UiElements.Place(header, 0, 0, width, 40);
        UiElements.Place(title.gameObject, 16, 0, width-90, 40);
        UiElements.Place(closeButton, width-46, 6, 38, 28);
        UiElements.Place(context.gameObject, 16, 42, width-32, 18);
        UiElements.Place(footer, 16, height-17, width-32, 17);
        footer.GetComponent<TextMeshProUGUI>().text = WorkroomStorage.Text("window_hint");
        title.text = Name(kind);
        context.text = LanguageText.Get(inRoom ? "workroom.layout.context.room" : "workroom.layout.context.shop");
        storage.Open(inRoom);
        state.Open(inRoom, false);
        face.SetActive(true);
        face.transform.SetAsLastSibling();
        canvas.gameObject.SetActive(true);
        if (!storageWasOpen) owner.RoomAudio.Play("storage_open");
    }

    internal void ShowProductionPicker(ProductionCycleDashboard dashboard)
    {
        if (PrepareServicePicker(dashboard.Current)) service.Show(dashboard);
    }

    internal void OpenBatchService(BatchServiceDashboard dashboard)
    {
        if (PrepareServicePicker(dashboard.Current)) service.Show(dashboard);
    }

    private bool PrepareServicePicker(bool current)
    {
        if (!UiElements.Alive(canvas)) Build();
        if (!uiContext.IsCurrent || !current) return false;
        service ??= new BatchServicePanel(owner, canvas, reference);
        canvas.gameObject.SetActive(true);
        return true;
    }

    private void Build()
    {
        owner.BeginUiBuild();
        try
        {
            var text = string.Join("", Name(Kind.Storage), Name(Kind.Components), Name(Kind.Motherboard), Name(Kind.Case),
                LanguageText.Get("workroom.layout.context.room"), LanguageText.Get("workroom.layout.context.shop"),
                LanguageText.Get("workroom.layout.not_open"), LanguageText.Get("workroom.layout.component_scope"),
                LanguageText.Get("workroom.layout.close_hint"), "Esc");
            foreach (var key in new[] { "take", "empty", "hint", "collect", "collect_result", "room_hint", "summary", "row", "broken", "pending",
                "stored", "taken", "full", "refused", "not_owned", "source_unsupported", "source_changed", "capture_failed",
                "failed", "recovery", "data_error", "unavailable", "invalid_position", "window_hint" })
                text += key == "collect_result" ? WorkroomStorage.Text(key, 0, 0, 0, 0) :
                    key == "summary" || key == "row" ? WorkroomStorage.Text(key, "", 0, 0) : WorkroomStorage.Text(key);
            text += WorkroomStorage.Text("selection_hint", 0) +
                WorkroomStorage.Text("selection_empty") + WorkroomStorage.Text("selected_result", 0, 0, 0, 0);
            foreach (var key in new[] { "unavailable", "source", "single", "invalid", "server_room", "unsupported",
                "no_slot", "ambiguous", "full", "changed" }) text += LanguageText.Get("workroom.mat." + key);
            text += "↑↓0123456789" + WorkroomComponentUi.FontText + WorkroomMachineUi.FontText + WorkroomStorageUi.FontText + WorkroomRecyclingUi.FontText;
            var font = UiFonts.Require((text) + (text));
            canvas = UiElements.NewCanvas("PCExpansion.WorkroomSubpanel", 32650);
            uiContext.Attach(canvas);
            reference = UiElements.New("PanelReference", canvas.transform);
            var referenceRect = UiElements.Rect(reference);
            referenceRect.anchorMin = referenceRect.anchorMax = referenceRect.pivot = new Vector2(.5f, .5f);
            referenceRect.sizeDelta = new Vector2(1280, 720);
            referenceRect.anchoredPosition = Vector2.zero;
            face = UiElements.Image(reference.transform, "PanelFace", new Color(.08f, .12f, .13f, 1), true).gameObject;
            UiElements.Place(face, 686, 74, WorkroomStorageUi.Width, WorkroomStorageUi.Height);
            WorkroomPanelSkin.Scene(face, "storage", false);
            UiElements.Place(face.transform.Find("OperationSurface").gameObject, 6, 38, 528, WorkroomStorageUi.Height-58);
            var bar = UiElements.Image(face.transform, "Header", new Color(.17f, .24f, .24f, 1), true);
            UiSurfaceAssets.Fill(bar, RenderingGeometry.WindowRadius, RenderingGeometry.Corners.Top);
            header = bar.gameObject;
            UiElements.Place(bar.gameObject, 0, 0, 540, 40);
            title = UiElements.Text(face.transform, "Title", "", font, 18, true);
            UiElements.Place(title.gameObject, 16, 0, 450, 40);
            var close = WorkroomPanelSkin.Button(canvas, face.transform, "Close", "Esc", font, 14, Close, playClickSound: false);
            closeButton = close;
            UiElements.Place(close, 494, 6, 38, 28);
            context = UiElements.Text(face.transform, "Context", "", font, 11, true);
            UiElements.Place(context.gameObject, 16, 42, 508, 18);
            var footerText = UiElements.Text(face.transform, "CloseHint", LanguageText.Get("workroom.layout.close_hint"), font, 9);
            footer = footerText.gameObject;
            UiElements.Place(footer, 16, WorkroomStorageUi.Height-17, 508, 17);
            storage = new WorkroomStorageUi(owner, canvas, face, font);
            components = new WorkroomComponentUi(uiState, owner.Placement, owner.PartProcessing, owner.Recycling, owner.ComponentAssembly, canvas, reference.transform, font);
            machines = new WorkroomMachineUi(uiState, owner.Placement, owner.MachineAssembly, canvas, reference.transform, font);
            recycling = components.Recycling;
            face.transform.Find("RoundedFrame").SetAsLastSibling();
            face.SetActive(false);
            canvas.gameObject.SetActive(false);

        }
        finally { owner.EndUiBuild(); }
    }

    private void Close()
    {
        if (storage?.CloseFilters() == true) return;
        if (!state.IsOpen) return;
        state.Close();
        HideFace();
        owner.RoomAudio.Play("storage_close");
    }

    private void HideFace()
    {
        uiState.InteractionVersion++;
        titleDragging = outsidePressed = false;
        if (OwnedUiCleanup.IsAlive(face)) storage?.Close();
        else storage?.Cancel();
        OwnedUiCleanup.Deactivate(face);
        owner.DismissOperationNotice();
    }

    private void CloseTop()
    {
        for (var index = reference.transform.childCount-1; index >= 0; index--)
        {
            var root = reference.transform.GetChild(index).gameObject;
            if (!root.activeInHierarchy || root.GetComponent<Image>()?.raycastTarget != true) continue;
            if (root.ReferenceKey() == face.ReferenceKey()) Close();
            else if (machines.OwnsRoot(root)) machines.CloseTop();
            else components.CloseTop();
            return;
        }
    }

    internal void Render(bool inRoom, bool stable, Rect viewport, bool roomDragging)
    {
        if (!UiElements.Alive(canvas)) return;
        if (inRoom && stable) roomPanelsActive = true;
        else if (roomPanelsActive || ComponentsOpen || MachinesOpen || recycling.Open)
        {
            components.Close();
            machines.Close();
            roomPanelsActive = false;
        }
        if (service?.Visible == true)
        {
            if (stable)
            {
                WorkroomView.Fit(reference, viewport);
                if (Input.GetKeyDown(KeyCode.Escape)) escapeFrame = Time.frameCount;
                WorkroomPickerUi.UpdateAll(uiState, !roomDragging);
                service.Update();
                WorkroomPanelSkin.Update(canvas, !roomDragging);
                return;
            }
            service.Close();
        }
        if (!PreviewOpen)
        {
            // A hidden canvas can still own the release of an earlier gesture.
            if (pointerOwned) SamplePointer();
            if (uiState.PressTracked || uiState.ClickedSlot != null) WorkroomAssemblySlotUi.SamplePointer(uiState);
            if (state.BlocksInput) state.Tick(inRoom, stable, false, WorkroomNativeContext.InputNeutral());
            var releasing = OwnsTextInput || state.BlocksInput;
            if (canvas.gameObject.activeSelf != releasing) canvas.gameObject.SetActive(releasing);
            uiState.Highlight.UpdateNative(stable && !inRoom);
            return;
        }
        WorkroomAssemblySlotUi.SamplePointer(uiState);
        SamplePointer();
        storage.UpdateInput(!roomDragging && !(WorkroomAutoFillUi.OwnsInput(uiState) || WorkroomPickerUi.OwnsInput(uiState)) && (!Input.GetMouseButtonDown(0) || FrontGroup(Input.mousePosition) == 0));
        UpdateOutsideClick(roomDragging);
        var wasOpen = state.IsOpen;
        var escape = OwnsEscape && !roomDragging && !storage.Composing && !WorkroomPickerUi.Composing(uiState) && Input.GetKeyDown(KeyCode.Escape);
        if (escape) escapeFrame = Time.frameCount;
        if (escape && (WorkroomPickerUi.CloseTop(uiState) || WorkroomAutoFillUi.CloseActive(uiState) || storage.CloseFilters())) escape = false;
        if (inRoom && stable && escape) CloseTop();
        state.Tick(inRoom, stable, escape && !inRoom, WorkroomNativeContext.InputNeutral());
        if (wasOpen && !state.IsOpen)
        {
            HideFace();
            // The shop's Esc path closes through the state machine rather than Close().
            if (escape && !inRoom) owner.RoomAudio.Play("storage_close");
        }
        WorkroomView.Fit(reference, viewport);
        canvas.gameObject.SetActive(state.IsOpen || ComponentsOpen || MachinesOpen || recycling.Open || recycling.OwnsTextInput || BlocksInput);
        var front = FrontGroup(Input.mousePosition);
        var scrolling = Input.mouseScrollDelta.y != 0;
        var allowPress = !roomDragging && !(global::ItemMouseDragHandler.current?.Native().isDragging ?? false);
        recycling.UpdateInput(allowPress && !(WorkroomAutoFillUi.OwnsInput(uiState) || WorkroomPickerUi.OwnsInput(uiState)) && !storage.OwnsTextInput, front == 3);
        if (StorageOpen)
        {
            MoveWindow(roomDragging);
            if (!scrolling || front == 0 || front == -1) storage.Update();
        }
        if (ComponentsOpen && (!scrolling || front is 1 or 3 or -1))
            components.Update(allowPress && !storage.OwnsTextInput && ComponentInFront(Input.mousePosition));
        if (MachinesOpen) machines.Update(allowPress && !OwnsTextInput && FrontGroup(Input.mousePosition) == 2);
        recycling.Update();
        WorkroomPickerUi.UpdateAll(uiState, allowPress && !IsDragging);
        WorkroomPanelSkin.Update(canvas, allowPress && !IsDragging);
        storage.UpdateInformation(!(WorkroomAutoFillUi.OwnsInput(uiState) || WorkroomPickerUi.OwnsInput(uiState)) && StorageOpen && FrontGroup(Input.mousePosition) == 0 && allowPress && !IsDragging);
        uiState.Highlight.UpdateNative( stable && !inRoom);
    }

    private void SamplePointer()
    {
        if (pointerFrame == Time.frameCount) return;
        pointerFrame = Time.frameCount;
        var down = false;
        var neutral = true;
        for (var i = 0; i < 7; i++)
        {
            down |= Input.GetMouseButtonDown(i);
            neutral &= !Input.GetMouseButton(i) && !Input.GetMouseButtonDown(i) && !Input.GetMouseButtonUp(i);
        }
        if (down && HitWindow(Input.mousePosition)) { pointerOwned = true; neutralFrames = 0; }
        if (!pointerOwned) return;
        neutralFrames = neutral ? neutralFrames+1 : 0;
        if (neutralFrames >= 2) pointerOwned = false;
    }

    private void UpdateOutsideClick(bool roomDragging)
    {
        if (!StorageOpen || roomDragging || IsDragging || owner.AudioSettings.BlocksInput ||
            WorkroomPickerUi.OwnsInput(uiState) || WorkroomAutoFillUi.OwnsInput(uiState) || !storage.CanDismissOutside ||
            (global::ItemMouseDragHandler.current?.Native().isDragging ?? false))
        { outsidePressed = false; return; }
        if (Input.GetMouseButtonDown(0))
        {
            outsidePressed = !HitFace(Input.mousePosition);
            outsideStart = Input.mousePosition;
        }
        if (!outsidePressed) return;
        var threshold = global::ItemMultiSelectHandler.current?.dragThreshold ?? 4f;
        if (!float.IsFinite(threshold) || threshold <= 0) threshold = 4f;
        // Inventory drag starts outside the box too. Wait for release and retain
        // the drag decision even if the pointer subsequently returns to its start.
        if (((Vector2)Input.mousePosition - outsideStart).sqrMagnitude >= threshold * threshold)
        { outsidePressed = false; return; }
        if (Input.GetMouseButtonUp(0))
        {
            outsidePressed = false;
            if (!HitFace(Input.mousePosition)) Close();
        }
        else if (!Input.GetMouseButton(0)) outsidePressed = false;
    }

    private void MoveWindow(bool roomDragging)
    {
        var rect = UiElements.Rect(face);
        var parent = UiElements.Rect(reference);
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, Input.mousePosition, null, out var point)) return;
        if (Input.GetMouseButtonDown(0) && !roomDragging && !(WorkroomAutoFillUi.OwnsInput(uiState) || WorkroomPickerUi.OwnsInput(uiState)) && !storage.FiltersOpen && FrontGroup(Input.mousePosition) == 0 && !(global::ItemMouseDragHandler.current?.Native().isDragging ?? false) &&
            RectTransformUtility.RectangleContainsScreenPoint(UiElements.Rect(header), Input.mousePosition, null) &&
            !RectTransformUtility.RectangleContainsScreenPoint(UiElements.Rect(closeButton), Input.mousePosition, null))
        { titleDragging = true; pressed = point; panelStart = rect.anchoredPosition; face.transform.SetAsLastSibling(); uiState.InteractionVersion++; WorkroomAssemblyWindow.Focus(uiState, face); }
        if (titleDragging && Input.GetMouseButton(0)) rect.anchoredPosition = panelStart + point-pressed;
        if (!Input.GetMouseButton(0)) titleDragging = false;
        var position = rect.anchoredPosition;
        position.x = Mathf.Clamp(position.x, 0, 1280-rect.rect.width);
        position.y = Mathf.Clamp(position.y, -720+rect.rect.height, 0);
        rect.anchoredPosition = storagePosition = position;
        placed = true;
    }

    internal void EnsureOverlay(LetterboxCanvasBatch batch = null)
    {
        WorkroomView.Overlay(canvas);
        storage?.EnsureOverlay(batch);
    }
    internal Canvas Canvas => canvas;

    public void Dispose()
    {
        ResetAssemblyHover();
        titleDragging = pointerOwned = outsidePressed = false;
        pointerFrame = escapeFrame = -1;
        neutralFrames = 0;
        var cleanup = new OwnedUiCleanup();
        cleanup.Run("panels.auto-fill", () => WorkroomAutoFillUi.Release(uiState));
        cleanup.Run("panels.service", () => { service?.Close(); service = null; });
        cleanup.Run("panels.picker", () => WorkroomPickerUi.Release(uiState));
        cleanup.Run("panels.highlight", uiState.Highlight.ClearNative);
        cleanup.Run("panels.stop", () => OwnedUiCleanup.DeactivateCanvas(canvas));
        cleanup.Run("panels.storage", () => { storage?.Release(); storage = null; });
        cleanup.Run("panels.components", () => { components?.Release(); components = null; });
        cleanup.Run("panels.machines", () => { machines?.Close(); machines = null; });
        cleanup.Run("panels.recycling", () => { recycling?.Release(); recycling = null; });
        // A failed child release may still need its parent objects on the retry.
        cleanup.ThrowIfFailed();
        cleanup.Run("panels.canvas", () =>
        {
            if (!ReferenceEquals(canvas, null))
            {
                WorkroomNativeContext.ForgetLetterboxCanvases(canvas, null, null);
                WorkroomPanelSkin.Forget(canvas);
                UiElements.Destroy(canvas);
            }
            canvas = null;
            activeRoomPreview = null;
            previewRequested = false;
            reference = face = header = closeButton = footer = null;
            title = context = null;
            state.Reset();
            uiState.EndView();
        });
        cleanup.ThrowIfFailed();
    }
}
