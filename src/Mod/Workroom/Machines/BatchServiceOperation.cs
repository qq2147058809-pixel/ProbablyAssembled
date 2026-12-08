using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

internal enum BatchServiceAction { Shallow, Deep, Repair }
internal enum BatchServiceOutcome { Rejected, Stale, Committed, Failed, Unknown }

// One click owns one immutable storage after-image and one native power action.
// Native callbacks are external boundaries: a failed attempt is retired, never replayed.
internal sealed class BatchServiceOperation
{
    internal sealed class Entry
    {
        internal readonly PlacementCandidate Candidate;
        internal BatchServiceAction Action { get; private set; }
        internal Entry(PlacementCandidate candidate, BatchServiceAction action) { Candidate = candidate; Action = action; }
        internal void Change(BatchServiceAction action) => Action = action;
    }
    internal sealed class View
    {
        internal readonly bool Allowed;
        internal readonly string Reason;
        internal readonly int Count, PowerFee, OutputCount;
        internal readonly long RepairFee, TotalFee;
        internal readonly IReadOnlyDictionary<string, int> Materials;
        internal View(string reason, int count, long repair, int power, int outputs, Dictionary<string, int> materials)
        {
            Reason = reason; Allowed = reason.Length == 0; Count = count; RepairFee = repair;
            PowerFee = power; TotalFee = checked(repair + power); OutputCount = outputs;
            Materials = new System.Collections.ObjectModel.ReadOnlyDictionary<string, int>(materials);
        }
    }
    private sealed class Activity { internal bool Running; }
    private static readonly ConditionalWeakTable<WorkroomDriver, Activity> activities = new();
    private readonly WorkroomDriver driver;
    private readonly GameItem machine;
    private readonly PlayerStore? owner;
    private readonly string? run;
    private readonly int slot;
    private readonly long epoch;
    private readonly Activity activity;
    private readonly List<Entry> selected = new();
    private readonly IReadOnlyList<Entry> readOnly;
    private bool retired;
    internal IReadOnlyList<Entry> Selected => readOnly;
    internal string LastReason { get; private set; } = "";

    internal BatchServiceOperation(WorkroomDriver driver, GameItem machine)
    {
        this.driver = driver; this.machine = machine; owner = NativeGameAccess.ExistingStore;
        run = owner?.runID; slot = owner?.saveSlotId ?? -1; epoch = driver.Storage.State.Epoch;
        readOnly = selected.AsReadOnly();
        activity = activities.GetValue(driver, value =>
        {
            var item = new Activity(); value.RegisterForeignTransfer(() => item.Running); return item;
        });
    }
    private bool SessionCurrent => ReferenceEquals(WorkroomDriver.Current, driver) && driver.Enabled && driver.SessionValid &&
        WorkroomNativeContext.InventoryTransferAllowed() &&
        owner != null && ReferenceEquals(NativeGameAccess.ExistingStore, owner) && owner.runID == run && owner.saveSlotId == slot &&
        driver.Storage.SessionMatches(owner) && driver.Storage.State.Ready && driver.Storage.State.Epoch == epoch;

    internal bool Supports(PlacementCandidate candidate, BatchServiceAction action)
    {
        var item = candidate.Item;
        if (!SessionCurrent || item.Identifier == BatchServiceMachine.Id || item.Count != 1 || item.Nodes.Count != 1 ||
            (!BatchServiceConversion.SealedCase(item) && (CollectionProtection.Contains(item) || CollectionAcquisition.BoxReward(item.Nodes[0].UniqueId)))) return false;
        if (action == BatchServiceAction.Repair)
            return BatchServiceConversion.Repairable(item,
                driver.CollectionEffects.Current.Ready && driver.CollectionEffects.Current.Benefits.UnlockHighTierBareCaseRepair);
        return (action == BatchServiceAction.Shallow || action == BatchServiceAction.Deep && BatchServiceMachine.HasDeepModule(machine)) &&
            BatchServiceConversion.Splittable(item);
    }
    internal bool TryToggle(PlacementCandidate candidate, BatchServiceAction action, out string reason)
    {
        if (activity.Running) { reason = "unavailable"; return false; }
        var existing = selected.FirstOrDefault(entry => entry.Candidate.Id == candidate.Id);
        if (existing != null) { selected.Remove(existing); reason = ""; return true; }
        if (selected.Count == 5) { reason = "limit"; return false; }
        if (!Supports(candidate, action)) { reason = action == BatchServiceAction.Deep ? "deep_locked" : "unsupported"; return false; }
        var ids = WorkroomItemCodec.Identities(candidate.Item).ToHashSet();
        if (selected.Any(entry => ids.Overlaps(WorkroomItemCodec.Identities(entry.Candidate.Item))))
        { reason = "duplicate"; return false; }
        selected.Add(new Entry(candidate, action)); retired = false; reason = ""; return true;
    }
    internal bool SetAction(string id, BatchServiceAction action, out string reason)
    {
        var entry = selected.FirstOrDefault(value => value.Candidate.Id == id);
        if (entry == null || activity.Running) { reason = "changed"; return false; }
        if (!Supports(entry.Candidate, action)) { reason = action == BatchServiceAction.Deep ? "deep_locked" : "unsupported"; return false; }
        entry.Change(action); retired = false; reason = ""; return true;
    }
    internal void Clear() { if (!activity.Running) { selected.Clear(); retired = false; } }

    private bool SourceCurrent(PlacementCandidate candidate, bool exact, IReadOnlyDictionary<UiReference, string>? graph = null)
    {
        if (!ReferenceEquals(candidate.Owner, driver.Placement) || candidate.Generation != driver.Placement.Generation ||
            candidate.Epoch != epoch || candidate.Revision != driver.Storage.State.Revision) return false;
        if (candidate.Origin != PlacementSource.Shop)
        {
            var record = driver.Storage.State.Find(candidate.Id);
            return record != null && record.Place is "room" or "box" && ReferenceEquals(record.Item, candidate.Item);
        }
        var native = candidate.Native;
        if (native == null || candidate.NativeLocation is not { } home) return false;
        if (graph == null)
        {
            if (!NativeInventoryAccess.CanTransfer(native) ||
                NativeInventoryAccess.InventoryKey(native.parentInventory!) != candidate.Inventory) return false;
        }
        else
        {
            var source = native.parentInventory?.As<GameGridInventory>();
            if (source == null || !graph.TryGetValue(source.ReferenceKey(), out var key) || key.Length == 0 ||
                key != candidate.Inventory || !NativeInventoryAccess.CanReadCandidate(native, source)) return false;
        }
        var pose = native.modifiedShape ?? native.shape;
        if (native.uniqueId != candidate.Item.Nodes[0].UniqueId || native.identifier != candidate.Item.Identifier ||
            pose.minX != home.X || pose.minY != home.Y || pose.orientation != home.Orientation || pose.flipped != home.Flipped) return false;
        return !exact || WorkroomItemCodec.Equivalent(candidate.Item, WorkroomItemCodec.Capture(native));
    }

    // Read-only: no Restore, native factory, money, input transfer or publication.
    internal View Preview()
    {
        var materials = new Dictionary<string, int>(StringComparer.Ordinal);
        long fee = 0; var outputs = 0; var power = 0;
        View Result(string reason) => new(reason, selected.Count, fee, power, outputs, materials);
        if (!SessionCurrent || retired || driver.Storage.CandidateCleanupPending || !driver.CollectionEffects.Current.Ready ||
            !BatchServiceMachine.CanOperate(machine)) return Result("unavailable");
        if (selected.Count == 0) return Result("empty");
        power = BatchServiceMachine.PowerCost(machine);
        var identities = new HashSet<int>();
        // A synchronous read-only preview shares one source graph. Native
        // processing/quotation callbacks below still use fresh commit checks.
        var graph = selected.Any(entry => entry.Candidate.Origin == PlacementSource.Shop)
            ? NativeInventoryAccess.CandidateGraph() : null;
        foreach (var entry in selected)
        {
            if (!SourceCurrent(entry.Candidate, false, graph)) return Result("changed");
            if (!Supports(entry.Candidate, entry.Action)) return Result(entry.Action == BatchServiceAction.Deep ? "deep_locked" : "unsupported");
            foreach (var id in WorkroomItemCodec.Identities(entry.Candidate.Item)) if (!identities.Add(id)) return Result("duplicate");
            if (entry.Action == BatchServiceAction.Repair)
            {
                foreach (var need in BatchServiceConversion.RepairMaterials(entry.Candidate.Item))
                    materials[need.Key] = checked((materials.TryGetValue(need.Key, out var amount) ? amount : 0) + need.Value);
            }
            else outputs = checked(outputs + BatchServiceConversion.OutputCount(entry.Candidate.Item, entry.Action == BatchServiceAction.Deep));
        }
        var inputs = selected.Select(entry => entry.Candidate.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var need in materials)
            if (driver.Storage.State.Items.Count(record => !inputs.Contains(record.Id) && WorkroomComponentParts.UsableMaterial(record, need.Key)) < need.Value)
                return Result("missing_materials");
        if (checked(fee + power) > int.MaxValue || owner!.GetCash() < fee + power) return Result("missing_cash");
        if (!BatchServiceMachine.CanPower(machine)) return Result("no_power");
        foreach (var entry in selected.Where(value => value.Action == BatchServiceAction.Repair && value.Candidate.Origin == PlacementSource.Shop))
        {
            var native = entry.Candidate.Native!; var target = native.parentInventory;
            if (target.IsInsertLocked() || !GeneralHelper.MayPlayerInsertInto(target) || !GeneralHelper.MayOwnershipAcceptItem(native, target))
                return Result("full");
        }
        return Result("");
    }

    private sealed class NativeInput
    {
        internal Entry Entry = null!;
        internal GameInventory Source = null!;
        internal WorkroomItemCodec.Candidate Original = null!;
        internal WorkroomItemCodec.Candidate? Returned;
        internal SlotMarker? Marker;
        internal bool Detached, Delivered;
    }

    internal BatchServiceOutcome Process()
    {
        if (activity.Running || retired) { LastReason = "unavailable"; return BatchServiceOutcome.Rejected; }
        var outcome = BatchServiceOutcome.Rejected;
        var natives = new List<NativeInput>();
        FormalStoragePublication? proof = null;
        var enteredNative = false;
        var ran = driver.Storage.TryRunCommand(() =>
        {
            activity.Running = true;
            try
            {
                var view = Preview(); LastReason = view.Reason;
                if (!view.Allowed) return;
                var revision = driver.Storage.State.Revision;
                var benefits = driver.CollectionEffects.Current.BenefitsRevision;
                var cash = owner!.GetCash();
                bool Current() => SessionCurrent && driver.Storage.State.Revision == revision &&
                    driver.CollectionEffects.Current.Ready && driver.CollectionEffects.Current.BenefitsRevision == benefits;
                if (selected.Any(entry => !SourceCurrent(entry.Candidate, true)) || !Current())
                { LastReason = "changed"; outcome = BatchServiceOutcome.Stale; return; }
                var inputs = selected.Select(entry => entry.Candidate.Id).ToHashSet(StringComparer.Ordinal);
                var next = driver.Storage.State.Items.Where(record => !inputs.Contains(record.Id)).ToList();
                var ledger = driver.Storage.State.Collection;
                foreach (var entry in selected)
                {
                    var source = entry.Candidate.Item;
                    WorkroomItemCodec.Snapshot? repaired = null;
                    if (entry.Action == BatchServiceAction.Repair)
                    {
                        var beforeMaterials = next.ToArray();
                        var needs = BatchServiceConversion.RepairMaterials(source);
                        foreach (var need in needs)
                            if (!PlacementRecords.ConsumeMaterial(next, need.Key, need.Value, WorkroomComponentParts.UsableMaterial))
                                throw new InvalidOperationException("已预检的整批维修耗材在计划中不足。");
                        repaired = BatchServiceConversion.Repair(source);
                        CollectionMaterialReturnAdapter.ReturnMaterial(next, beforeMaterials, source, needs);
                        CollectionAcquisition.RecordRepair(ledger, source,
                            ComponentCatalog.Find(source.Identifier) is { Owner.IsCase: true, Tier: 3 });
                        if (entry.Candidate.Origin != PlacementSource.Shop)
                        {
                            var original = driver.Storage.State.Find(entry.Candidate.Id)!;
                            next.Add(WorkroomStorageState.Copy(original, item: repaired));
                        }
                    }
                    else
                    {
                        next.AddRange(BatchServiceConversion.Split(source, entry.Action == BatchServiceAction.Deep, Current)
                            .Select(item => new WorkroomStorageState.Record { Place = "box", Item = item }));
                        if (BatchServiceConversion.SealedCase(source)) CollectionAcquisition.OpenBox(ledger, source);
                    }
                    if (!Current()) { LastReason = "changed"; outcome = BatchServiceOutcome.Stale; return; }
                    if (entry.Candidate.Origin == PlacementSource.Shop)
                    {
                        var native = entry.Candidate.Native!;
                        var captured = WorkroomItemCodec.Capture(native, out var nodes);
                        if (!WorkroomItemCodec.Equivalent(source, captured) || !SourceCurrent(entry.Candidate, false))
                        { LastReason = "changed"; outcome = BatchServiceOutcome.Stale; return; }
                        var input = new NativeInput { Entry = entry, Source = native.parentInventory,
                            Original = new WorkroomItemCodec.Candidate { Root = native, Nodes = nodes } };
                        natives.Add(input);
                        if (repaired != null)
                        {
                            input.Returned = WorkroomItemCodec.Restore(repaired);
                            var home = entry.Candidate.NativeLocation!;
                            var shape = input.Returned.Root.modifiedShape ?? input.Returned.Root.shape;
                            input.Marker = new SlotMarker { item = input.Returned.Root, inventory = input.Source,
                                itemGridShape = new GridShapeBuilder(shape).SetTransform(home.X, home.Y, home.Flipped, home.Orientation).Build(), numTransfer = 1 };
                        }
                    }
                }
                if (selected.Any(entry => BatchServiceConversion.SealedCase(entry.Candidate.Item)))
                    ledger = CollectionStateCodec.Rebind(ledger, next);
                proof = driver.Storage.PrepareExternalCollectionReplacement(next, ledger, epoch, revision);
                bool ReturnCurrent(NativeInput input) => input.Returned == null ||
                    !input.Source.IsInsertLocked() && GeneralHelper.MayPlayerInsertInto(input.Source) &&
                    GeneralHelper.MayOwnershipAcceptItem(input.Returned.Root, input.Source);
                // All factories and restore callbacks have finished. Ordinary changes
                // still reject without touching any player input, cash or power.
                if (!Current() || owner.GetCash() != cash || selected.Any(entry => !SourceCurrent(entry.Candidate, true) || !Supports(entry.Candidate, entry.Action)) ||
                    !BatchServiceMachine.CanOperate(machine) || !BatchServiceMachine.CanPower(machine) ||
                    BatchServiceMachine.PowerCost(machine) != view.PowerFee || natives.Any(input => !ReturnCurrent(input)))
                { LastReason = "changed"; outcome = BatchServiceOutcome.Stale; return; }
                retired = true; enteredNative = true;
                foreach (var input in natives)
                {
                    var root = input.Original.Root;
                    var result = WorkroomTransferProtocol.Detach(() => input.Source.Expel(root),
                        () => WorkroomStorage.Contains(input.Source, root), () => root.parentInventory != null);
                    input.Detached = result.State == WorkroomTransferProtocol.DetachState.Detached;
                    if (!input.Detached || !Current()) throw new InvalidOperationException("拆修机原件交接未完成。", result.Failure);
                }
                if (!Current() || owner.GetCash() != cash - view.RepairFee || !BatchServiceMachine.UsePower(machine))
                    throw new InvalidOperationException("拆修机现金或供电在原生回调期间变化，本次操作已结束。");
                if (!Current()) throw new InvalidOperationException("拆修机使用回调已经切换会话。");
                if (BatchServiceWorkroomHost.IsHosted(machine))
                {
                    BatchServiceWorkroomHost.IncludeState(machine, next);
                    proof = driver.Storage.PrepareExternalCollectionReplacement(next, ledger, epoch, revision);
                }
                foreach (var input in natives)
                {
                    if (input.Returned != null)
                    {
                        if (!input.Marker!.IsValid() || input.Marker.targetItem != null || input.Marker.TryAcceptOnce(-1) != 1)
                            throw new InvalidOperationException("拆修机维修原件未能按已预检位置归还。");
                        input.Delivered = true;
                        if (!WorkroomStorage.Contains(input.Source, input.Returned.Root) || !GeneralHelper.IsItemOwned(input.Returned.Root))
                            throw new InvalidOperationException("拆修机维修原件归还归属无法确认。");
                    }
                    WorkroomItemCodec.Destroy(input.Original);
                    if (!Current()) throw new InvalidOperationException("拆修机原件清理回调已经切换会话。");
                }
                driver.Storage.ApplyExternalPublication(proof);
                outcome = BatchServiceOutcome.Committed; LastReason = ""; selected.Clear();
            }
            catch (Exception error)
            {
                LastReason = "failed";
                var observed = proof == null ? CashRepairOutcome.NotCommitted : driver.Storage.InspectForwardPublication(proof);
                outcome = observed == CashRepairOutcome.Committed ? BatchServiceOutcome.Committed :
                    enteredNative || observed == CashRepairOutcome.Unknown ? BatchServiceOutcome.Unknown : BatchServiceOutcome.Failed;
                if (outcome == BatchServiceOutcome.Committed) selected.Clear();
                retired = true;
                Core.Log?.Error("拆修机本次操作失败，不自动重复扣发：" + error);
            }
            finally
            {
                try
                {
                    void CleanLoose(WorkroomItemCodec.Candidate candidate)
                    {
                        if (candidate.Cleaned || candidate.Root.parentInventory != null) return;
                        try { WorkroomItemCodec.Destroy(candidate); }
                        catch (Exception cleanup)
                        {
                            retired = true; LastReason = "failed";
                            if (outcome != BatchServiceOutcome.Committed) outcome = BatchServiceOutcome.Unknown;
                            Core.Log?.Error("拆修机游离物品清理失败：" + cleanup);
                        }
                    }
                    foreach (var input in natives)
                    {
                        if (!input.Delivered && input.Returned != null) CleanLoose(input.Returned);
                        if (input.Detached) CleanLoose(input.Original);
                    }
                }
                finally { activity.Running = false; }

            }
        });
        if (!ran) LastReason = "unavailable";
        else if (BatchServiceWorkroomHost.IsHosted(machine))
        {
            try
            {
                if (!BatchServiceWorkroomHost.FlushAll(driver) && outcome == BatchServiceOutcome.Committed)
                {
                    LastReason = "failed";
                    Core.Log?.Warning("拆修已提交，工作间设备状态未能全部归存。");
                }
            }
            catch (Exception error) when (outcome == BatchServiceOutcome.Committed)
            {
                LastReason = "failed";
                Core.Log?.Error("拆修已提交，归存工作间设备快照失败：" + error);
            }
        }
        return outcome;
    }
}
