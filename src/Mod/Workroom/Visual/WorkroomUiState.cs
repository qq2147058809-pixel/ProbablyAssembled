using System;
using System.Collections.Generic;
using UnityEngine;

namespace PCExpansion;

// One Driver owns persistent UI choices and the current view's shared interaction state.
internal sealed partial class WorkroomUiState
{
    internal readonly WorkroomDriver Driver;
    internal WorkroomUiContext? Context;
    internal (WorkroomStorageState? State, long Epoch, string Query, string Category, string Condition, string Type, string Assembly) SavedFilters =
        (null, -1, "", "all", "all", "all", "all");
    internal PlacementSource PickerSources = PlacementSource.All;
    internal int SourceRevision;
    internal readonly List<WorkroomPickerUi> Pickers = new();
    internal WorkroomPickerUi? ActivePicker;
    internal WorkroomAutoFillUi? ActiveAutoFill;
    internal WorkroomStorageUi? ActiveStorage;
    internal bool PickerPointerOwned, AutoFillPointerOwned;
    internal int PickerNeutralFrames, PickerInputFrame = -1, PickerEscapeFrame = -1;
    internal int AutoFillNeutralFrames, AutoFillInputFrame = -1;
    internal string? PreviewSlot;
    internal long InteractionVersion, SlotLayoutVersion;
    internal WorkroomAssemblyWindow? DraggedWindow;
    internal GameObject? FocusedRoot;
    internal WorkroomAssemblySlotUi? ClickedSlot;
    internal string? ClickedId;
    internal long ClickEpoch, ClickRevision, ClickInteraction;
    internal float ClickedAt;
    internal Vector2 ClickedPosition, PressPosition;
    internal bool PressTracked, PressMoved;
    internal int PressFrame = -1;
    internal readonly WorkroomCandidateHighlight Highlight;

    internal WorkroomUiState(WorkroomDriver driver)
    {
        Driver = driver;
        Highlight = new WorkroomCandidateHighlight(this, driver.Placement);
    }

    internal void BeginView(WorkroomUiContext context) { Context = context; }

    // Native cleanup is performed independently by Panels before forgetting any references.
    internal void EndView()
    {
        Context = null; ActiveStorage = null; ActivePicker = null; ActiveAutoFill = null;
        Pickers.Clear(); DraggedWindow = null; PreviewSlot = null; FocusedRoot = null;
        InteractionVersion++; SlotLayoutVersion++;
        ClickedSlot = null; ClickedId = null; PressTracked = PressMoved = false; PressFrame = -1;
        PickerPointerOwned = AutoFillPointerOwned = false;
        PickerNeutralFrames = AutoFillNeutralFrames = 0;
        PickerInputFrame = PickerEscapeFrame = AutoFillInputFrame = -1;
    }

    internal void SessionLeaving()
    {
        EndView();
        SavedFilters = (null, -1, "", "all", "all", "all", "all");
        PickerSources = PlacementSource.All; SourceRevision++;
        checkedFrame = ConsumedFrame = -1; consumed = false;
    }
    internal void Release() => SessionLeaving();

    internal WorkroomStorageState.Record? At(string slot) => Driver.Storage.State.FindSlot(slot);
    internal bool Ready(long epoch) => Driver.Storage.State.Ready && Driver.Storage.State.Epoch == epoch &&
        !Driver.Storage.Busy && !Driver.Storage.CandidateCleanupPending;
    internal int BoardTier(string family) => At(family + ".body") is { } body &&
        WorkroomComponentTemplates.TryPart(body.Item.Identifier, out var template, out var kind, out _) &&
        template.Key == family && kind == "body" ? 1 : 0;
    internal int BodyTier(string family) => At(WorkroomMachineAssembly.MainSlot(family))?.Item is { } body &&
        WorkroomMachineAssembly.IsBody(family, body) ? ComponentCatalog.Find(body.Identifier)!.Tier : 0;
    internal void Notice(RoomAudioRuntime? audio, string key, params object[] args)
    {
        Driver.Storage.NotifyText(WorkroomComponentTemplates.Text(key, args));
        audio?.Notice(key);
    }

    private bool Current(WorkroomUiContext context) => ReferenceEquals(Context, context) &&
        ReferenceEquals(context.Owner, Driver) && ReferenceEquals(WorkroomDriver.Current, Driver) && context.IsCurrent;

    internal bool AllowsControl(WorkroomUiContext context, GameObject control) =>
        Current(context) && WorkroomStorageUi.AllowsControl(this, control);
    internal bool AllowsButton(WorkroomUiContext context, GameObject button) =>
        Current(context) && (WorkroomPickerUi.OwnsInput(this) ? WorkroomPickerUi.AllowsButton(this, button) :
            WorkroomAutoFillUi.OwnsInput(this) ? WorkroomAutoFillUi.AllowsButton(this, button) :
            WorkroomStorageUi.AllowsControl(this, button));
}
