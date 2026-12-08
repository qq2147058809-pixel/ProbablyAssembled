using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

// Owns temporary return candidates until the existing Storage delivery receipt takes them.
internal static class ReturnPlanner
{
    private static WorkroomStorageState State => (WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).State;
    internal sealed class NativeReturn
    {
        internal WorkroomStorageState.Record Record = null!;
        internal WorkroomItemCodec.Candidate Candidate = null!;
        internal SlotMarker Marker = null!;
        internal bool Delivered;
    }
    internal sealed class Plan : IDisposable
    {
        internal List<WorkroomStorageState.Record> Managed = new();
        internal List<NativeReturn> Native = new();
        public void Dispose()
        {
            foreach (var part in Native)
            {
                if (part.Delivered || part.Candidate.Native.Custodian.PlacementOwnsCandidate(part.Candidate) || part.Candidate.Cleaned) continue;
                // Destroy itself retains a failed candidate before throwing.
                // Do not read native parent pointers outside that owning boundary.
                try { WorkroomItemCodec.Destroy(part.Candidate); }
                catch (Exception error) { Core.Log?.Warning("归还候选清理待恢复：" + error.Message); }
            }
        }
    }
    internal static bool CanReturn(IReadOnlyList<WorkroomStorageState.Record> selected, string? incoming = null)
    {
        // Hover/previews check managed capacity and native destination access.
        // Native restore/placement is deferred to the actual command boundary.
        using var plan = Build(selected, incoming, native: false);
        return plan != null;
    }
    internal static Plan? Build(IReadOnlyList<WorkroomStorageState.Record> selected, string? incoming = null, bool native = true, Func<bool>? current = null)
        => BuildForReturn(selected, out _, incoming, native, current);

    internal static Plan? BuildForReturn(IReadOnlyList<WorkroomStorageState.Record> selected, out bool full,
        string? incoming = null, bool native = true, Func<bool>? current = null)
    {
        full = false;
        var plan = new Plan(); var success = false;
        var owner = NativeGameAccess.ExistingStore; var run = owner?.runID; var slot = owner?.saveSlotId;
        var epoch = State.Epoch; var revision = State.Revision;
        bool Current() => State.Ready && State.Epoch == epoch && State.Revision == revision &&
            ReferenceEquals(NativeGameAccess.ExistingStore, owner) && owner != null && owner.runID == run &&
            owner.saveSlotId == slot && (WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).SessionMatches(owner) && (current?.Invoke() ?? true);
        try
        {
            var ids = selected.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
            var next = State.Items.Where(r => !ids.Contains(r.Id) && r.Id != incoming).ToList();
            var deferredRoom = new List<WorkroomStorageState.Record>();
            foreach (var record in selected.OrderByDescending(r => r.Item.Footprint.Width * r.Item.Footprint.Height))
            {
                if (!Current()) return null;
                var origin = record.ReturnTo;
                if (origin?.Place == "shop")
                {
                    var target = NativeInventoryAccess.Inventory(origin.Inventory);
                    if (target == null || target.IsInsertLocked() || target.IsRemoveLocked() || !GeneralHelper.MayPlayerInsertInto(target)) return null;
                    if (!native) continue;
                    var candidate = WorkroomItemCodec.Restore(record.Item);
                    var entry = new NativeReturn { Record = record, Candidate = candidate }; plan.Native.Add(entry);
                    if (!Current()) return null;
                    var root = candidate.Root; var shape = root.modifiedShape ?? root.shape;
                    var reserved = selected.Where(other => other.Id != record.Id && other.ReturnTo?.Place == "shop" &&
                        other.ReturnTo.Inventory == origin.Inventory).Select(other => new {
                            Home = other.ReturnTo!, Shape = WorkroomItemCodec.Reorient(other.Item, other.ReturnTo!.Orientation).Footprint }).ToArray();
                    var preferred = new GridShapeBuilder(shape).SetTransform(origin.X, origin.Y, origin.Flipped, origin.Orientation).Build();
                    bool Valid(GridShape value, bool reserve = true) => target.CheckInventorySlotStillValid(root, value, root.modifiedState) &&
                        GeneralHelper.MayOwnershipAcceptItem(root, target) && !plan.Native.Any(other => other != entry &&
                        other.Marker != null && other.Marker.inventory.ReferenceKey() == target.ReferenceKey() && Overlap(value, other.Marker.itemGridShape)) &&
                        (!reserve || !reserved.Any(other => value.minX < other.Home.X + other.Shape.Width && other.Home.X <= value.maxX &&
                            value.minY < other.Home.Y + other.Shape.Height && other.Home.Y <= value.maxY));
                    GridShape? placement = Valid(preferred, reserve: false) ? preferred : null;
                    if (placement == null)
                    {
                        var grid = target.inventoryShape;
                        for (var y = grid.minY; y <= grid.maxY && placement == null; y++)
                            for (var x = grid.minX; x <= grid.maxX && placement == null; x++)
                            {
                                var proposed = new GridShapeBuilder(shape).SetTransform(x, y, origin.Flipped, origin.Orientation).Build();
                                if (Valid(proposed)) placement = proposed;
                            }
                    }
                    if (placement == null) { full = Current(); return null; }
                    entry.Marker = new SlotMarker { item = root, inventory = target, itemGridShape = placement, numTransfer = 1 };
                }
                else
                {
                    var copy = PlacementRecords.ReturnManaged(next, deferredRoom, record, WorkroomItemCodec.Reorient);
                    plan.Managed.Add(copy);
                }
            }
            if (!Current()) return null;
            if (!WorkroomStorageState.PlaceAll(next, deferredRoom)) { full = true; return null; }
            success = true; return plan;
        }
        finally { if (!success) plan.Dispose(); }
    }
    private static bool Overlap(GridShape a, GridShape b)
    {
        // Bounding rectangles are conservative for holes; no native occupancy
        // is changed merely to reserve the rest of this return batch.
        return a.minX <= b.maxX && b.minX <= a.maxX && a.minY <= b.maxY && b.minY <= a.maxY;
    }
    internal static bool Commit(PlacementRuntime runtime, Plan plan, long epoch)
    {
        if (!WorkroomNativeContext.InventoryTransferAllowed()) return false;
        if (plan.Native.Count == 0)
        {
            if (State.Epoch != epoch || plan.Managed.Any(p => State.Find(p.Id)?.Place != "slot")) return false;
            var ids = plan.Managed.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
            return runtime.Publish(State.Items.Where(p => !ids.Contains(p.Id)).Concat(plan.Managed).ToList());
        }
        var all = plan.Native.Select(p => p.Record).Concat(plan.Managed.Select(p => State.Find(p.Id)!))
            .OrderBy(p => p.Slot.EndsWith(".body", StringComparison.Ordinal) ? 1 : 0).ToArray();
        foreach (var record in all)
        {
            if (!WorkroomNativeContext.InventoryTransferAllowed() || State.Epoch != epoch || !ReferenceEquals(State.Find(record.Id), record)) return false;
            var native = plan.Native.FirstOrDefault(p => p.Record.Id == record.Id);
            if (native != null)
            { if (!(WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).DeliverPlacement(runtime, native.Record, native.Candidate, native.Marker)) return false; native.Delivered = true; }
            else
            {
                var replacement = plan.Managed.Single(p => p.Id == record.Id);
                if (!runtime.Publish(State.Items.Select(p => p.Id == record.Id ? replacement : p).ToList())) return false;
            }
        }
        return true;
    }
}
