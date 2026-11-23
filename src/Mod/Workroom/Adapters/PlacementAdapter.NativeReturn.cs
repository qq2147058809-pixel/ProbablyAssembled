using System;

namespace PCExpansion;

internal sealed partial class PlacementAdapter
{
    internal bool InstallEquipment(PlacementRuntime runtime, GameItem machine, WorkroomStorageState.Record record, long epoch)
    {
        if (!Available(epoch) || !driver.CanUseBatchService(machine) || !NativeInventoryAccess.CanTransfer(machine) ||
            !ReferenceEquals(State.Find(record.Id), record)) return false;
        var candidate = WorkroomItemCodec.Restore(record.Item);
        var delivered = false;
        try
        {
            var bay = ProductionCycleDashboard.EquipmentBay(machine, candidate.Root);
            var marker = bay.TryFindOneValidInventorySlot(candidate.Root);
            if (marker != null && marker.IsValid() && marker.targetItem == null)
                delivered = driver.Storage.DeliverPlacement(runtime, record, candidate, marker, machineTarget: machine);
            return delivered;
        }
        finally
        {
            if (!delivered && !candidate.Cleaned && !driver.Storage.PlacementOwnsCandidate(candidate))
                WorkroomItemCodec.Destroy(candidate);
        }
    }
    internal bool ReturnToShop(PlacementRuntime runtime, string id, long epoch)
    {
        if (!WorkroomNativeContext.InventoryTransferAllowed() || !Available(epoch)) return false;
        var record = State.Find(id);
        if (record == null || record.Place is not ("room" or "box")) return false;
        var result = false;
        {
            if (State.Epoch != epoch || !ReferenceEquals(State.Find(id), record)) return false;
            var candidate = WorkroomItemCodec.Restore(record.Item);
            try
            {
                if (!SessionCurrent) return false;
                var root = candidate.Root;
                SlotMarker? marker = null;
                var home = record.ReturnTo;
                if (home?.Place == "shop" && NativeInventoryAccess.Inventory(home.Inventory) is { } target &&
                    !target.IsInsertLocked() && !target.IsRemoveLocked() && GeneralHelper.MayPlayerInsertInto(target))
                {
                    var shape = new GridShapeBuilder(root.modifiedShape ?? root.shape)
                        .SetTransform(home.X, home.Y, home.Flipped, home.Orientation).Build();
                    if (GeneralHelper.MayOwnershipAcceptItem(root, target) &&
                        target.CheckInventorySlotStillValid(root, shape, root.modifiedState))
                        marker = new SlotMarker { item = root, inventory = target, itemGridShape = shape, numTransfer = 1 };
                }
                // A vanished/occupied home falls back only to the player's main grid.
                var main = EmporiumEntry.Instance?.invElement;
                if (marker == null && main != null && main.GetParentItem() == null &&
                    !main.IsInsertLocked() && !main.IsRemoveLocked() && GeneralHelper.MayPlayerInsertInto(main))
                {
                    var found = main.TryFindOneValidInventorySlot(root, true);
                    if (found != null && found.inventory != null && found.inventory.ReferenceKey() == main.ReferenceKey() &&
                        found.targetItem == null && found.numTransfer == 1 && found.IsValid() &&
                        GeneralHelper.MayOwnershipAcceptItem(root, main) &&
                        main.CheckInventorySlotStillValid(root, found.itemGridShape, root.modifiedState)) marker = found;
                }
                if (marker == null) { runtime.Feedback("return_full"); return false; }
                result = driver.Storage.DeliverPlacement(runtime, record, candidate, marker);
                if (result)
                {
                    runtime.Feedback("returned");
                }
                else runtime.Feedback("unavailable");
            }
            finally
            {
                if (!driver.Storage.PlacementOwnsCandidate(candidate) && !candidate.Cleaned && !result)
                    try { WorkroomItemCodec.Destroy(candidate); }
                    catch (Exception error) { runtime.Report("cleanup", error); }
            }
        }
        return result;
    }
}
