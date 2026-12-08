using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

[Flags] internal enum PlacementSource { Room = 1, Box = 2, Shop = 4, All = 7 }
internal enum PlacementOutcome { Rejected, Stale, Committed, Partial, Failed, Unknown }

internal sealed class PlacementCandidate
{
    internal readonly PlacementRuntime Owner;
    internal readonly long Generation, Epoch, Revision;
    internal readonly string Id, Inventory;
    internal readonly WorkroomItemCodec.Snapshot Item;
    internal readonly PlacementSource Origin;
    internal readonly GameItem? Native;
    internal readonly WorkroomStorageState.Origin? NativeLocation;
    internal PlacementCandidate(PlacementRuntime owner, long generation, long epoch, long revision, string id,
        WorkroomItemCodec.Snapshot item, PlacementSource origin, GameItem? native = null, string inventory = "",
        WorkroomStorageState.Origin? location = null)
    { Owner = owner; Generation = generation; Epoch = epoch; Revision = revision; Id = id; Item = item;
        Origin = origin; Native = native; Inventory = inventory; NativeLocation = location; }
    internal string SourceName => PlacementAdapter.Text(Origin == PlacementSource.Room ? "source_room" : Origin == PlacementSource.Box ? "source_box" : "source_shop") +
        (Origin == PlacementSource.Shop ? " · " + PlacementAdapter.Text("inventory_" + (Inventory.StartsWith("container:", StringComparison.Ordinal) ? "container" : Inventory)) : "");
}
internal sealed class PlacementCandidates
{
    internal readonly IReadOnlyList<PlacementCandidate> Items;
    internal readonly bool Complete;
    internal PlacementCandidates(IEnumerable<PlacementCandidate> items, bool complete)
    { Items = Array.AsReadOnly(items.ToArray()); Complete = complete; }
}

// One operation guard, not a second native custodian. Storage owns native
// acquisition/delivery receipts; this runtime owns only its managed publication.
internal sealed class PlacementRuntime
{
    private readonly PlacementAdapter adapter;
    private object? operation;
    private bool executing, changed;
    private long generation, operationGeneration;
    private FormalStoragePublication? pending;
    internal PlacementRuntime(PlacementAdapter adapter) { this.adapter = adapter; }
    internal WorkroomStorage Storage => adapter.Storage;
    internal readonly PlacementPreferences Preferences = new();
    internal bool AutoReturn { get; set; } = true;
    internal PlacementOutcome LastOutcome { get; private set; }
    internal long Generation => generation;
    internal bool InProgress => executing;
    internal bool OperationValid => !executing || operationGeneration == generation;
    internal bool Pending => executing || pending != null || adapter.Storage.NativePlacementPending;
    internal bool OwnsOperation(object lease) => executing && ReferenceEquals(operation, lease) && pending == null;
    internal void ResetPreviews()
    {
        generation++;
        adapter.ResetBodyPreview();
    }
    internal bool Current(PlacementCandidate candidate) => ReferenceEquals(candidate.Owner, this) &&
        candidate.Generation == generation && candidate.Epoch == adapter.Storage.State.Epoch &&
        candidate.Revision == adapter.Storage.State.Revision && adapter.SessionCurrent;
    internal PlacementCandidate FromRecord(WorkroomStorageState.Record record, long epoch) =>
        new(this, generation, epoch, adapter.Storage.State.Revision, record.Id, record.Item,
            record.Place == "room" ? PlacementSource.Room : PlacementSource.Box);
    internal bool BeginQuery() => adapter.BeginQuery();
    internal PlacementCandidates Candidates(PlacementSource sources, Func<string, bool>? shopIdentifierFilter = null) =>
        Read(() => adapter.Candidates(this, sources, shopIdentifierFilter), new PlacementCandidates(Array.Empty<PlacementCandidate>(), false));
    internal PlacementCandidate? NativeCandidate(GameItem item) =>
        Read<PlacementCandidate?>(() => adapter.NativeCandidate(this, item), null);
    internal string Reason(string slot, PlacementCandidate candidate, bool repair = false) =>
        !Current(candidate) || Pending ? PlacementAdapter.Text("changed") : adapter.Reason(slot, candidate, repair);
    internal bool Suitable(string slot, WorkroomItemCodec.Snapshot item, bool replacing = false, bool repair = false) =>
        adapter.Suitable(slot, item, replacing, repair);
    internal string HoverRefusal(string slot, WorkroomItemCodec.Snapshot item, bool repair) =>
        adapter.SuitabilityReason(slot, item, replacing: false, repair: repair);
    internal bool CanReturn(IReadOnlyList<WorkroomStorageState.Record> selected, string? incoming = null) =>
        !Pending && adapter.CanReturn(selected, incoming);
    internal bool Select(PlacementCandidate candidate, string slot, long epoch, bool repair = false, int? orientation = null) =>
        Execute(() => Current(candidate) && adapter.Select(this, candidate, slot, epoch, repair, orientation));
    internal bool Stage(string id, string slot, long epoch, int orientation) => Stage(id, slot, epoch, orientation, repair: false);
    internal bool Stage(string id, string slot, long epoch, int orientation, bool repair)
    {
        var record = adapter.Storage.State.Find(id);
        return record != null && record.Place is "room" or "box" &&
            Select(FromRecord(record, epoch), slot, epoch, repair, orientation);
    }
    internal bool CanRouteBody(WorkroomStorageState.Record source) => !Pending && adapter.CanRouteBody(source);
    internal bool StoreNative(GameItem item) => AcquireNative(item, notifyStored: true);
    internal bool AcquireNative(GameItem item, bool notifyStored)
    {
        var result = Execute(() => adapter.Storage.AcquirePlacement(this, item, out _));
        if (result && notifyStored) adapter.NotifyStorage(this, "stored");
        return result;
    }
    internal bool ReturnModeSlots(bool assemblyMode, long epoch) => ReturnSlots(assemblyMode ?
        StagingRules.ComponentModeSlots() : new[] { WorkroomComponentAssembly.Disassembly }, epoch);
    internal bool ReturnSlots(IEnumerable<string> slots, long epoch) =>
        Execute(() => adapter.ReturnSlots(this, slots, epoch, out _));
    internal RepairReturnOutcome ReturnRepairedSource(string id, long epoch)
    {
        if (!AutoReturn) return RepairReturnOutcome.Disabled;
        var full = false;
        var returned = Execute(() =>
            adapter.ReturnSlots(this, new[] { WorkroomComponentAssembly.Disassembly }, epoch, out full, id) &&
            LastOutcome != PlacementOutcome.Failed);
        if (returned) return RepairReturnOutcome.Returned;
        return full && LastOutcome == PlacementOutcome.Stale ? RepairReturnOutcome.Full : RepairReturnOutcome.Unavailable;
    }
    internal bool TransferToRoom(GameItem item, long epoch) => Execute(() => adapter.TransferToRoom(this, item, epoch));
    internal bool Take(string id, bool inRoom, long epoch) => Execute(() => adapter.Take(this, id, inRoom, epoch));
    internal bool MoveRoom(string id, int x, int y, long epoch, int? orientation = null) =>
        Execute(() => adapter.MoveRoom(this, id, x, y, epoch, orientation));
    internal bool StoreRoom(string id, long epoch, int? orientation = null) =>
        Execute(() => adapter.StoreRoom(this, id, epoch, orientation));
    internal bool StoreRoomGroup(IReadOnlyList<WorkroomStorage.RoomDrop> drops, long epoch) =>
        Execute(() => adapter.StoreRoomGroup(this, drops, epoch));
    internal bool InstallEquipment(GameItem machine, WorkroomStorageState.Record record, long epoch) =>
        Execute(() => adapter.InstallEquipment(this, machine, record, epoch));
    internal bool ReturnToShop(string id, long epoch) => Execute(() => adapter.ReturnToShop(this, id, epoch));
    internal bool TryPlan(string id, long epoch, int orientation, PlacementSurface surface, out PlacementStageView? plan, out string failure) =>
        adapter.TryPlan(id, epoch, orientation, surface, out plan, out failure);
    internal bool TryStage(string id, long epoch, int orientation, PlacementSurface surface, out PlacementStageView? plan, out string failure)
    {
        PlacementStageView? completed = null; var reason = "workroom.mat.unavailable";
        var result = Execute(() => adapter.TryStage(this, id, epoch, orientation, surface, out completed, out reason));
        plan = completed; failure = result ? "" : reason; return result;
    }
    internal bool CanMoveGroup(IReadOnlyList<WorkroomStorage.RoomDrop> items, int dx, int dy, long epoch) =>
        !Pending && adapter.CanMoveGroup(items, dx, dy, epoch);
    internal bool MoveGroup(IReadOnlyList<WorkroomStorage.RoomDrop> items, int dx, int dy, long epoch) =>
        Execute(() => adapter.MoveGroup(this, items, dx, dy, epoch));

    internal bool SortRoom(bool componentsFirst, long epoch, long revision) =>
        Execute(() => adapter.SortRoom(this, componentsFirst, epoch, revision));
    internal IReadOnlyList<string> CollectRecycling(IReadOnlyList<PlacementCandidate> candidates, long epoch, out bool complete)
    {
        var acquired = new List<string>();
        complete = Execute(() => adapter.CollectRecycling(this, candidates, epoch, acquired));
        return acquired;
    }

    internal sealed class AutoFillToken
    {
        internal readonly PlacementRuntime Owner;
        internal readonly long Generation;
        private readonly AutoFillPlanner.Plan plan;
        internal bool Used;
        internal AutoFillToken(PlacementRuntime owner, long generation, AutoFillPlanner.Plan plan)
        { Owner = owner; Generation = generation; this.plan = plan; }
        internal bool Confirm(PlacementRuntime runtime, bool partial)
        {
            if (!ReferenceEquals(Owner, runtime) || Generation != runtime.generation || Used) return false;
            Used = true;
            return runtime.Execute(() => runtime.adapter.ApplyAutoFill(runtime, plan, partial));
        }
    }
    internal sealed class AutoFillView
    {
        internal readonly AutoFillToken? Token;
        internal readonly bool CanFill, Complete, Limit;
        internal readonly int AddedCount;
        internal readonly IReadOnlyList<string> Messages;
        internal AutoFillView(AutoFillToken? token, AutoFillPlanner.Plan plan)
        { Token = token; CanFill = token != null && plan.CanFill; Complete = plan.Complete; Limit = plan.Limit; AddedCount = plan.Added.Count;
            Messages = Array.AsReadOnly(plan.Messages.ToArray()); }
    }
    internal AutoFillView PreviewAutoFill(string family, bool machine, long epoch, AutoFillSolver.Options options)
    {
        ResetPreviews();
        var ticket = generation;
        var unavailable = new AutoFillPlanner.Plan();
        unavailable.Messages.Add(AutoFillPlanner.Text("unavailable"));
        return Read(() =>
        {
            var plan = adapter.PreviewAutoFill(family, machine, epoch, options.Copy());
            return new AutoFillView(ticket == generation ? new AutoFillToken(this, ticket, plan) : null, plan);
        }, new AutoFillView(null, unavailable));
    }
    internal bool ConfirmAutoFill(AutoFillToken? token, bool partial)
    {
        return token?.Confirm(this, partial) ?? false;
    }
    private T Read<T>(Func<T> read, T refused)
    {
        if (Pending) return refused;
        var ticket = generation;
        executing = true; operation = new object(); operationGeneration = generation;
        T result = refused;
        try
        {
            adapter.Storage.TryRunPlacementCommand(this, operation, () => { adapter.BeginOperation(); if (adapter.CanStart) result = read(); });
            return ticket == generation && adapter.SessionCurrent ? result : refused;
        }
        catch (Exception error) { Report("preview", error); ResetPreviews(); return refused; }
        finally { operation = null; executing = false; }
    }
    private bool Execute(Func<bool> action)
    {
        if (executing || !RecoverPending() || !BatchServiceWorkroomHost.FlushForPlacement(adapter.Storage))
        { LastOutcome = PlacementOutcome.Rejected; return false; }
        executing = true; operation = new object(); operationGeneration = generation; changed = false;
        var complete = false;
        LastOutcome = PlacementOutcome.Rejected;
        try { adapter.Storage.TryRunPlacementCommand(this, operation, () => { adapter.BeginOperation(); if (adapter.CanStart) complete = action(); }); }
        catch (Exception error)
        {
            Report("execute", error);
            if (pending != null) Inspect();
            LastOutcome = pending != null || adapter.Storage.NativePlacementPending ? PlacementOutcome.Unknown :
                changed ? PlacementOutcome.Partial : PlacementOutcome.Failed;
        }
        finally { operation = null; executing = false; ResetPreviews(); }
        if (pending != null || adapter.Storage.NativePlacementPending) LastOutcome = PlacementOutcome.Unknown;
        else if (complete) LastOutcome = PlacementOutcome.Committed;
        else if (changed) LastOutcome = PlacementOutcome.Partial;
        else if (LastOutcome == PlacementOutcome.Rejected) LastOutcome = PlacementOutcome.Stale;
        return complete && LastOutcome == PlacementOutcome.Committed;
    }
    internal bool Publish(IReadOnlyList<WorkroomStorageState.Record> next)
    {
        if (!executing || pending != null) throw new InvalidOperationException("放置命令没有当前发布租约。");
        if (!adapter.SessionCurrent) return false;
        var state = adapter.Storage.State;
        pending = adapter.Storage.PrepareExternalReplacement(next, state.Epoch, state.Revision);
        try { adapter.Storage.ApplyExternalPublication(pending); }
        catch (Exception error) { LastOutcome = PlacementOutcome.Failed; Report("publish", error); }
        var outcome = Inspect();
        if (outcome == CashRepairOutcome.Committed) { changed = true; return true; }
        return false;
    }
    internal void MarkProgress() => changed = true;
    private CashRepairOutcome Inspect()
    {
        if (pending == null) return CashRepairOutcome.NotCommitted;
        try
        {
            var result = adapter.Storage.InspectForwardPublication(pending);
            pending = null;
            return result;
        }
        catch (Exception error) { pending = null; Report("inspect", error); return CashRepairOutcome.Unknown; }
    }
    internal bool RecoverPending() => !executing && adapter.Storage.RecoverPending();
    internal void Feedback(string key, params object[] args)
        => OperationNotices.Feedback(() => adapter.Feedback(key, args));
    internal void Report(string phase, Exception error) => Core.Log?.Warning("工作间放置 " + phase + "：" + error);
}
