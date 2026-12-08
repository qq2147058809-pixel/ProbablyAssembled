using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

internal sealed partial class PlacementAdapter
{
    private readonly WorkroomDriver driver;
    private PlayerStore? owner;
    private string? run;
    private int slot;
    private long epoch;
    private Dictionary<UiReference, string>? queryGraph;
    private WorkroomStorageState State => driver.Storage.State;
    internal WorkroomStorage Storage => driver.Storage;
    internal PlacementAdapter(WorkroomDriver driver) { this.driver = driver; }
    internal bool CanStart => ReferenceEquals(WorkroomDriver.Current, driver) && driver.SessionValid &&
        SessionCurrent && !driver.Storage.CandidateCleanupPending && State.PendingRecords.Count == 0;
    internal void BeginOperation()
    {
        owner = NativeGameAccess.ExistingStore; run = owner?.runID; slot = owner?.saveSlotId ?? 0; epoch = State.Epoch;
    }
    internal bool SessionCurrent => ReferenceEquals(WorkroomDriver.Current, driver) && driver.Enabled && owner != null &&
        ReferenceEquals(NativeGameAccess.ExistingStore, owner) && owner.runID == run && owner.saveSlotId == slot &&
        driver.Storage.SessionMatches(owner) && State.Ready && State.Epoch == epoch && driver.Placement.OperationValid;
    private bool Available(long expected) => driver.SessionValid && State.Epoch == expected &&
        !driver.Storage.CandidateCleanupPending && State.PendingRecords.Count == 0;
    internal static string Text(string key, params object[] args) => key == "platform_mismatch"
        ? LanguageText.Get("workroom.mat.platform_mismatch") : LanguageText.Get("workroom.convenience." + key, args);
    internal void Feedback(string key, object[] args)
    { driver.Storage.NotifyText(Text(key, args)); driver.RoomAudio.Notice(key); }
    internal bool BeginQuery()
    {
        try { queryGraph = NativeInventoryAccess.CandidateGraph(); return true; }
        catch (Exception error) { queryGraph = new(); driver.Placement.Report("query", error); return false; }
    }
    internal PlacementCandidates Candidates(PlacementRuntime runtime, PlacementSource sources, Func<string, bool>? shopIdentifierFilter)
    {
        var result = new List<PlacementCandidate>(); var complete = true;
        if (!WorkroomNativeContext.InventoryTransferAllowed() || !Available(State.Epoch)) return new(result, false);
        var currentEpoch = State.Epoch; var revision = State.Revision; var ticket = runtime.Generation;
        foreach (var record in State.Items)
        {
            var source = record.Place == "room" ? PlacementSource.Room : record.Place == "box" ? PlacementSource.Box : 0;
            if (source != 0 && (sources & source) != 0)
                result.Add(new PlacementCandidate(runtime, ticket, currentEpoch, revision, record.Id, record.Item, source));
        }
        if ((sources & PlacementSource.Shop) == 0) return new(result, complete);
        try
        {
            var graph = NativeInventoryAccess.Inventories().ToArray();
            var unique = graph.GroupBy(pair => pair.Key, StringComparer.Ordinal).Where(group => group.Count() == 1)
                .Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
            var keys = graph.ToDictionary(pair => pair.Grid.ReferenceKey(), pair => unique.Contains(pair.Key) ? pair.Key : "");
            foreach (var pair in graph)
            {
                var source = pair.Grid; var key = keys[source.ReferenceKey()];
                if (key.Length == 0) { complete = false; continue; }
                foreach (var item in source.childItems.ToArray())
                {
                    if (item == null || shopIdentifierFilter != null && !shopIdentifierFilter(item.identifier)) continue;
                    try
                    {
                        if (!NativeInventoryAccess.CanReadCandidate(item, source)) continue;
                        var snapshot = WorkroomItemCodec.Capture(item);
                        if (!NativeInventoryAccess.CanReadCandidate(item, source) || !SessionCurrent || runtime.Generation != ticket)
                        { complete = false; continue; }
                        result.Add(new PlacementCandidate(runtime, ticket, currentEpoch, revision, "native:" + snapshot.Nodes[0].UniqueId,
                            snapshot, PlacementSource.Shop, item, key, NativeInventoryAccess.Remember(item, key)));
                    }
                    catch (Exception error) { complete = false; runtime.Report("candidate", error); }
                }
            }
            var current = NativeInventoryAccess.CandidateGraph();
            if (!SessionCurrent || State.Revision != revision || runtime.Generation != ticket ||
                keys.Count != current.Count || keys.Any(pair => !current.TryGetValue(pair.Key, out var key) || key != pair.Value))
            { result.RemoveAll(candidate => candidate.Origin == PlacementSource.Shop); complete = false; }
            queryGraph = current;
        }
        catch (Exception error)
        { result.RemoveAll(candidate => candidate.Origin == PlacementSource.Shop); complete = false; runtime.Report("candidates", error); }
        return new(result, complete);
    }
    internal PlacementCandidate? NativeCandidate(PlacementRuntime runtime, GameItem item)
    {
        if (!WorkroomNativeContext.InventoryTransferAllowed() || !Available(State.Epoch)) return null;
        var epoch = State.Epoch; var revision = State.Revision; var ticket = runtime.Generation;
        var source = item.parentInventory?.As<GameGridInventory>();
        if (source == null || !NativeInventoryAccess.CanReadCandidate(item, source)) return null;
        var graph = NativeInventoryAccess.CandidateGraph();
        if (!graph.TryGetValue(source.ReferenceKey(), out var key) || key.Length == 0) return null;
        var snapshot = WorkroomItemCodec.Capture(item);
        // Capture may invoke native callbacks. Recheck the actual source graph,
        // but never capture the unrelated same-model goods in that graph.
        var after = NativeInventoryAccess.CandidateGraph();
        if (!SessionCurrent || State.Epoch != epoch || State.Revision != revision || runtime.Generation != ticket ||
            !NativeInventoryAccess.CanReadCandidate(item, source) || graph.Count != after.Count ||
            graph.Any(pair => !after.TryGetValue(pair.Key, out var current) || current != pair.Value)) return null;
        return new PlacementCandidate(runtime, ticket, epoch, revision, "native:" + snapshot.Nodes[0].UniqueId,
            snapshot, PlacementSource.Shop, item, key, NativeInventoryAccess.Remember(item, key));
    }
    private bool Current(PlacementCandidate candidate, bool freshGraph, long? operationRevision = null)
    {
        if (!Available(candidate.Epoch) || State.Revision != (operationRevision ?? candidate.Revision)) return false;
        if (candidate.Origin != PlacementSource.Shop)
        {
            var record = State.Find(candidate.Id);
            return record != null && record.Place == (candidate.Origin == PlacementSource.Room ? "room" : "box") &&
                ReferenceEquals(record.Item, candidate.Item);
        }
        var native = candidate.Native; var home = native?.parentInventory;
        var grid = home?.As<GameGridInventory>();
        if (native == null || grid == null || !NativeInventoryAccess.CanReadCandidate(native, grid)) return false;
        var graph = freshGraph ? NativeInventoryAccess.CandidateGraph() : queryGraph;
        var pose = native.modifiedShape ?? native.shape;
        return graph != null && graph.TryGetValue(home.ReferenceKey(), out var key) && key == candidate.Inventory &&
            native.uniqueId == candidate.Item.Nodes[0].UniqueId && native.identifier == candidate.Item.Identifier &&
            native.unitCount == candidate.Item.Count && candidate.NativeLocation is { } origin && pose != null &&
            pose.minX == origin.X && pose.minY == origin.Y && pose.orientation == origin.Orientation && pose.flipped == origin.Flipped;
    }
    internal static HashSet<string> Expanded(IEnumerable<string> requested) => StagingRules.Expanded(requested);
    private static string Target(string slot, WorkroomItemCodec.Snapshot item) => slot == WorkroomComponentAssembly.EntryBoard &&
        WorkroomComponentTemplates.TryPart(item.Identifier, out var family, out var kind, out _) && kind == "body" ?
        WorkroomComponentAssembly.Slot(family, "body") : slot;
    private static HashSet<string> Replaced(string slot, WorkroomItemCodec.Snapshot item) => slot == WorkroomComponentAssembly.EntryBoard ?
        StagingRules.ComponentModeSlots() : Expanded(new[] { Target(slot, item) });
    internal bool Suitable(string slot, WorkroomItemCodec.Snapshot item, bool replacing = false, bool repair = false)
        => SuitabilityReason(slot, item, replacing, repair).Length == 0;
    private static string SlotRefusal(string target, WorkroomItemCodec.Snapshot item, Func<string, WorkroomStorageState.Record?> find) =>
        target == WorkroomMachineAssembly.CpuSlot ? WorkroomMachineAssembly.CpuSlotRefusal(item, find) :
        WorkroomComponentAssembly.Accepts(target, item, find) ? "" : "incompatible";

    internal string SuitabilityReason(string slot, WorkroomItemCodec.Snapshot item, bool replacing, bool repair)
    {
        if (!State.Ready || !WorkroomItemCodec.CanUseOne(item)) return "incompatible";
        var repairBody = repair && (slot == MachineLayout.MainSlot("motherboard") || slot == MachineLayout.MainSlot("case"));
        if (slot != WorkroomComponentAssembly.Disassembly && !repairBody && !WorkroomComponentAssembly.Intact(item)) return "incompatible";
        var target = Target(slot, item);
        var excluded = replacing ? Replaced(slot, item) : null;
        WorkroomStorageState.Record? Find(string value) => excluded?.Contains(value) == true ? null : State.FindSlot(value);
        var refusal = SlotRefusal(target, item, Find);
        if (refusal.Length != 0 || !WorkroomMachineAssembly.ValidSlot(target)) return refusal;
        return FitsStagedTiers(target, item, Find) ? "" : "incompatible";
    }
    private static bool FitsStagedTiers(string target, WorkroomItemCodec.Snapshot item, Func<string, WorkroomStorageState.Record?> find)
    {
        var family = target.StartsWith("machine.motherboard.", StringComparison.Ordinal) ? "motherboard" : "case";
        var items = WorkroomMachineAssembly.Slots(family).Select(find).Where(record => record != null).Select(record => record!.Item).Append(item);
        var parts = new List<(string Kind, int Tier)>();
        foreach (var snapshot in items)
        {
            if (snapshot.Nodes[0].Machine is { } machine)
                parts.AddRange(WorkroomMachineAssembly.Flatten(machine).Select(part => (WorkroomMachineAssembly.KindForTag(part.TypeTag), part.Tier)));
            else if (CollectionHardwareProfiles.TryComponent(snapshot.Identifier, out var profile)) parts.Add((profile.Kind, profile.Tier));
            else if (ComponentCatalog.Find(snapshot.Identifier) is { } spec && !(family == "case" && spec.Owner.Tag == ComponentCatalog.CaseTag))
                parts.Add((WorkroomMachineAssembly.KindForTag(spec.Owner.Tag), WorkroomComponentAssembly.Configuration(snapshot)));
        }
        return StagingRules.CompatibleTiers(parts, ComponentCatalog.AmdEnabled);
    }
    internal string Reason(string slot, PlacementCandidate candidate, bool repair)
    {
        try
        {
            if (!Current(candidate, false)) return Text("changed");
            var refusal = SuitabilityReason(slot, candidate.Item, true, repair);
            if (refusal.Length != 0) return Text(refusal);
            var selected = State.Items.Where(record => record.Place == "slot" && Replaced(slot, candidate.Item).Contains(record.Slot)).ToArray();
            return ReturnPlanner.CanReturn(selected, candidate.Origin == PlacementSource.Shop ? null : candidate.Id) ? "" : Text("return_full");
        }
        catch (Exception error) { driver.Placement.Report("reason", error); return Text("unavailable"); }
    }
    internal bool CanReturn(IReadOnlyList<WorkroomStorageState.Record> selected, string? incoming) => ReturnPlanner.CanReturn(selected, incoming);
    internal bool Select(PlacementRuntime runtime, PlacementCandidate candidate, string slot, long expected, bool repair, int? orientation)
    {
        if (!Available(expected) || !Current(candidate, true)) return false;
        var refusal = SuitabilityReason(slot, candidate.Item, true, repair);
        if (refusal.Length != 0) { runtime.Feedback(refusal); return false; }
        var selected = State.Items.Where(record => record.Place == "slot" && Replaced(slot, candidate.Item).Contains(record.Slot)).ToArray();
        using var prepared = ReturnPlanner.Build(selected, candidate.Origin == PlacementSource.Shop ? null : candidate.Id, current: () => SessionCurrent);
        if (prepared == null) { runtime.Feedback("return_full"); return false; }
        var id = candidate.Id;
        if (candidate.Origin == PlacementSource.Shop)
        {
            if (!Current(candidate, true) || !WorkroomItemCodec.Equivalent(candidate.Item, WorkroomItemCodec.Capture(candidate.Native!))) return false;
            if (!driver.Storage.AcquirePlacement(runtime, candidate.Native!, out id)) return false;
        }
        var record = State.Find(id);
        if (!SessionCurrent || record == null || record.Place is not ("room" or "box")) return false;
        refusal = SuitabilityReason(slot, record.Item, true, repair);
        if (refusal.Length != 0) { runtime.Feedback(refusal); return false; }
        var result = StageWithReturns(runtime, record, Target(slot, record.Item), selected, expected, orientation,
            candidate.Origin == PlacementSource.Shop ? record.ReturnTo! : PlacementRecords.Remember(record), out var failure, prepared);
        runtime.Feedback(result ? "selected" : failure);
        return result;
    }
    internal bool ReturnSlots(PlacementRuntime runtime, IEnumerable<string> slots, long expected,
        out bool full, string? repairedId = null)
    {
        full = false;
        if (!Available(expected)) return false;
        var requested = Expanded(slots);
        var selected = State.Items.Where(record => record.Place == "slot" && requested.Contains(record.Slot)).ToArray();
        if (repairedId != null && (selected.Length != 1 || selected[0].Id != repairedId)) return false;
        if (selected.Length == 0) return true;
        using var plan = ReturnPlanner.BuildForReturn(selected, out full, current: () => SessionCurrent);
        if (plan == null)
        {
            if (repairedId == null) runtime.Feedback(full ? "return_full" : "unavailable");
            return false;
        }
        if (!SessionCurrent) return false;
        var result = ReturnPlanner.Commit(runtime, plan, expected);
        if (repairedId == null) runtime.Feedback(result ? "returned" : "unavailable");
        return result;
    }
    internal bool StageWithReturns(PlacementRuntime runtime, WorkroomStorageState.Record record, string target,
        IReadOnlyList<WorkroomStorageState.Record> selected, long expected, int? orientation,
        WorkroomStorageState.Origin returnTo, out string failure, ReturnPlanner.Plan? prepared = null)
    {
        failure = "changed"; var revision = State.Revision;
        bool Fresh() => SessionCurrent && Available(expected) && State.Revision == revision &&
            ReferenceEquals(State.Find(record.Id), record) && record.Place is "room" or "box" &&
            selected.All(part => part.Place == "slot" && ReferenceEquals(State.Find(part.Id), part));
        if (!Fresh()) return false;
        var stagedItem = orientation is { } turn ? WorkroomItemCodec.Reorient(record.Item, turn) : record.Item;
        using var owned = prepared == null ? ReturnPlanner.Build(selected, record.Id, current: () => SessionCurrent) : null;
        var plan = prepared ?? owned;
        if (plan == null) { failure = "return_full"; return false; }
        if (!Fresh()) return false;
        var returning = selected.Select(part => part.Id).ToHashSet(StringComparer.Ordinal);
        WorkroomStorageState.Record? FindRetainedSlot(string slot)
        {
            var found = State.FindSlot(slot);
            return found != null && !returning.Contains(found.Id) ? found : null;
        }
        var refusal = SlotRefusal(target, record.Item, FindRetainedSlot);
        if (refusal.Length != 0) { failure = refusal; return false; }
        if (plan.Native.Count == 0)
        {
            var next = State.Items.Where(part => !returning.Contains(part.Id)).ToList();
            next.AddRange(plan.Managed);
            var staged = next.Where(part => part.Place == "slot").ToDictionary(part => part.Slot, StringComparer.Ordinal);
            PlacementRecords.FillSlot(next, staged, record, target, stagedItem, returnTo);
            if (!Fresh() || !runtime.Publish(next)) return false;
            failure = ""; return true;
        }
        var held = WorkroomStorageState.Copy(record, "box", ""); held.ReturnTo = returnTo; held.HasReturnTo = true;
        if (!runtime.Publish(State.Items.Select(part => part.Id == record.Id ? held : part).ToList())) return false;
        held = State.Find(record.Id)!;
        if (held == null || held.Place != "box") return false;
        failure = "unavailable";
        if (!ReturnPlanner.Commit(runtime, plan, expected)) return false;
        if (!SessionCurrent || !ReferenceEquals(State.Find(record.Id), held)) return false;
        refusal = SlotRefusal(target, held.Item, State.FindSlot);
        if (refusal.Length != 0) { failure = refusal; return false; }
        var final = State.Items.ToList(); var slots = final.Where(part => part.Place == "slot").ToDictionary(part => part.Slot, StringComparer.Ordinal);
        PlacementRecords.FillSlot(final, slots, held, target, stagedItem, held.ReturnTo);
        if (!runtime.Publish(final)) return false;
        failure = ""; return true;
    }
    internal bool TransferToRoom(PlacementRuntime runtime, GameItem item, long expected)
    {
        if (!Available(expected) || !NativeInventoryAccess.CanTransfer(item)) return false;
        if (BatchServiceWorkroomHost.IsMachine(item.identifier))
        {
            if (!driver.Storage.AcquirePlacement(runtime, item, out _, machineToRoom: true)) return false;
            runtime.Feedback("transferred"); return true;
        }
        var snapshot = WorkroomItemCodec.Capture(item);
        if (!State.FindSpace(new WorkroomStorageState.Record { Item = snapshot }, out _, out _)) { runtime.Feedback("room_full"); return false; }
        if (!driver.Storage.AcquirePlacement(runtime, item, out var id)) return false;
        var record = State.Find(id);
        if (!SessionCurrent || State.Epoch != expected || record?.Place != "box") return false;
        var next = State.Items.Where(part => part.Id != id).ToList();
        if (!WorkroomStorageState.PlaceAll(next, new[] { WorkroomStorageState.Copy(record) })) { runtime.Feedback("room_full"); return false; }
        if (!runtime.Publish(next)) return false;
        runtime.Feedback("transferred"); return true;
    }
}
