using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

internal sealed partial class WorkroomStorage
{
    // One in-flight native boundary. Stable legacy cleanup/batch receipts remain
    // with this same custodian; the placement runtime never duplicates them.
    private sealed class NativePlacementReceipt
    {
        private readonly WorkroomStorage storage;
        internal readonly bool Acquisition;
        internal readonly PlayerStore Owner;
        internal readonly PCExpansion.FormalR02.FormalStorage Writer;
        internal readonly string Run;
        internal readonly int Slot;
        internal readonly long Epoch;
        internal readonly WorkroomStorageState.Record Record;
        internal readonly WorkroomItemCodec.Candidate Candidate;
        internal readonly GameInventory? Source;
        internal readonly SlotMarker? Marker;
        internal FormalStoragePublication? Proof;
        internal WorkroomStorageState.Document? ReservationAfter;
        internal int Phase, AfterPhase;
        internal bool Attempted;
        internal WorkroomStorageState.Record? RoomDestination;
        internal NativePlacementReceipt(WorkroomStorage storage, bool acquisition, WorkroomStorageState.Record record,
            WorkroomItemCodec.Candidate candidate, GameInventory? source, SlotMarker? marker)
        {
            this.storage = storage; Acquisition = acquisition; Record = record; Candidate = candidate; Source = source; Marker = marker;
            Owner = NativeGameAccess.ExistingStore ?? throw new InvalidOperationException("原生交接没有当前会话。");
            Writer = storage.Writer; Run = Owner.runID; Slot = Owner.saveSlotId; Epoch = storage.State.Epoch;
        }
        internal bool Current => ReferenceEquals(storage.Writer, Writer) && Owner.runID == Run &&
            Owner.saveSlotId == Slot && storage.SessionMatches(Owner) && storage.State.Epoch == Epoch;
    }
    private NativePlacementReceipt? nativePlacement;
    internal bool NativePlacementPending => nativePlacement != null;

    private bool PublishNative(NativePlacementReceipt receipt, FormalStoragePublication proof, int afterPhase)
    {
        if (afterPhase == 1)
        {
            if (receipt.ReservationAfter != null) throw new InvalidOperationException("原生交接不能重复预约。");
            receipt.ReservationAfter = proof.AfterDocument;
        }
        receipt.Proof = proof; receipt.AfterPhase = afterPhase;
        try { ApplyExternalPublication(proof); }
        catch (Exception error) { Core.Log?.Warning("原生交接发布待确认：" + error.Message); }
        return InspectNative(receipt) && receipt.Phase == afterPhase;
    }
    private bool InspectNative(NativePlacementReceipt receipt)
    {
        if (!receipt.Current) return false;
        if (receipt.Proof == null) return true;
        var state = InspectForwardPublication(receipt.Proof);
        if (state == PCExpansion.Logic.Workroom.CashRepairOutcome.Unknown) return false;
        receipt.Proof = null;
        if (state == PCExpansion.Logic.Workroom.CashRepairOutcome.Committed)
        { receipt.Phase = receipt.AfterPhase; State.RefreshExternalPublication(); return true; }
        // A proven unpublished reservation can be cancelled in this same recovery.
        return receipt.Phase == 0;
    }
    private FormalStoragePublication NativeReplacement(NativePlacementReceipt receipt,
        IReadOnlyList<WorkroomStorageState.Record> next) => receipt.Phase == 0
        ? PrepareExternalReplacement(next, State.Epoch, State.Revision)
        : State.PreparePlacementCompletion(next, null, State.Epoch, State.Revision, receipt);

    // Only the live Storage custodian can finish its own persisted reservation.
    // A forward inspection can prove After even when proof bookkeeping threw.
    internal bool OwnsPlacementCompletion(object ticket, PCExpansion.FormalR02.FormalStorage writer,
        WorkroomStorageState.Document before)
    {
        if (!busy) return false;
        if (nativePlacement is { } receipt && ReferenceEquals(ticket, receipt) && receipt.Phase == 1 &&
            receipt.Proof == null && receipt.Current && ReferenceEquals(writer, receipt.Writer) &&
            ReferenceEquals(before, receipt.ReservationAfter)) return true;
        return batchCustody is { } chunk && ReferenceEquals(ticket, chunk) && chunk.Phase == 1 &&
            chunk.Proof == null && chunk.Current && ReferenceEquals(writer, chunk.Writer) &&
            ReferenceEquals(before, chunk.ReservationAfter);
    }

    private bool FinishNative(NativePlacementReceipt receipt)
    {
        if (!receipt.Current || !InspectNative(receipt)) return false;
        if (receipt.Phase == 0)
        {
            // The reservation did not publish. No expel/accept may be invented
            // during recovery, and an acquired source must never be destroyed.
            if (!receipt.Acquisition) WorkroomItemCodec.Destroy(receipt.Candidate);
            nativePlacement = null; return true;
        }
        if (receipt.Phase == 3)
        {
            State.RefreshExternalPublication();
            nativePlacement = null;
            return true;
        }
        var root = receipt.Candidate.Root;
        if (!receipt.Attempted)
        {
            if (receipt.Acquisition)
            {
                // The reserve image published but the callback was never entered.
                if (!PublishNative(receipt, State.PrepareTransferredRemoval(receipt.Record.Id, root, receipt), 3)) return false;
            }
            else
            {
                WorkroomItemCodec.Destroy(receipt.Candidate);
                var next = State.Items.Select(record => record.Id == receipt.Record.Id ? receipt.Record : record).ToList();
                if (!PublishNative(receipt, NativeReplacement(receipt, next), 3)) return false;
            }
        }
        else if (receipt.Acquisition)
        {
            if (!receipt.Candidate.Cleaned && root.parentInventory != null)
            {
                // It stayed at source or another inventory acquired it. Readback
                // releases only the reservation; recovery never expels it again.
                if (!PublishNative(receipt, State.PrepareTransferredRemoval(receipt.Record.Id, root, receipt), 3)) return false;
            }
            else
            {
                WorkroomItemCodec.Destroy(receipt.Candidate);
                var next = State.Items.Select(record => record.Id == receipt.Record.Id ?
                    receipt.RoomDestination ?? WorkroomStorageState.Copy(record, "box", "") : record).ToList();
                if (!PublishNative(receipt, NativeReplacement(receipt, next), 3)) return false;
            }
        }
        else if (!receipt.Candidate.Cleaned && IsPlaced(root, receipt.Marker!.inventory, receipt.Record.Item.Count) && GeneralHelper.IsItemOwned(root))
        {
            if (!PublishNative(receipt, State.PrepareTransferredRemoval(receipt.Record.Id, root, receipt), 3)) return false;
        }
        else if (receipt.Candidate.Cleaned || root.parentInventory == null)
        {
            WorkroomItemCodec.Destroy(receipt.Candidate);
            var next = State.Items.Select(record => record.Id == receipt.Record.Id ? receipt.Record : record).ToList();
            if (!PublishNative(receipt, NativeReplacement(receipt, next), 3)) return false;
        }
        else return false;
        if (receipt.Phase != 3) return false;
        nativePlacement = null;
        return true;
    }
    internal bool AcquirePlacement(PlacementRuntime runtime, GameItem item, out string id, bool machineToRoom = false)
    {
        id = "";
        if (!busy || !runtime.InProgress || !runtime.OperationValid || nativePlacement != null || !NativeInventoryAccess.CanTransfer(item)) return false;
        if (!machineToRoom && BatchServiceWorkroomHost.IsMachine(item.identifier))
        { Notify("unsupported_item"); return false; }
        if (!CollectionSaveAdmission.BeforeStore(item)) return false;
        var origin = NativeInventoryAccess.Remember(item);
        var owner = NativeGameAccess.ExistingStore; var epoch = State.Epoch; var revision = State.Revision;
        var source = item.parentInventory;
        var snapshot = WorkroomItemCodec.Capture(item, out var nodes);
        if (!ReferenceEquals(NativeGameAccess.ExistingStore, owner) || State.Epoch != epoch || State.Revision != revision ||
            !NativeInventoryAccess.CanTransfer(item) || !Contains(source, item) || !runtime.OperationValid) return false;
        var record = new WorkroomStorageState.Record { Item = snapshot, Place = "cleanup", ReturnTo = origin, HasReturnTo = true };
        var candidate = new WorkroomItemCodec.Candidate { Root = item, Nodes = nodes };
        var receipt = new NativePlacementReceipt(this, true, record, candidate, source, null);
        if (machineToRoom)
        {
            var room = WorkroomStorageState.Copy(record, "room", "");
            if (!State.FindSpace(room, out var x, out var y)) return false;
            room.X = x; room.Y = y; receipt.RoomDestination = room;
        }
        nativePlacement = receipt; // Before the first writer call.
        var next = State.Items.ToList(); next.Add(record);
        if (!PublishNative(receipt, NativeReplacement(receipt, next), 1) || !runtime.OperationValid) return false;
        receipt.Attempted = true;
        var detached = WorkroomTransferProtocol.Detach(() => source!.Expel(item), () => Contains(source, item), () => item.parentInventory != null);
        if (!receipt.Current) return false;
        if (!FinishNative(receipt)) return false;
        if (detached.State != WorkroomTransferProtocol.DetachState.Detached) return false;
        var stored = State.Find(record.Id);
        if (stored?.Place != (machineToRoom ? "room" : "box")) return false;
        id = stored.Id; runtime.MarkProgress(); return true;
    }
    internal bool DeliverPlacement(PlacementRuntime runtime, WorkroomStorageState.Record record,
        WorkroomItemCodec.Candidate candidate, SlotMarker marker, bool playerTarget = false, GameItem? machineTarget = null)
    {
        if (!busy || !runtime.InProgress || !runtime.OperationValid || nativePlacement != null) return false;
        var root = candidate.Root; var target = marker.inventory;
        if (!ReferenceEquals(State.Find(record.Id), record) || target == null ||
            (machineTarget == null ? !(playerTarget ? PlayerTargets() : Sources()).Any(source => source.ReferenceKey() == target.ReferenceKey()) :
                !NativeInventoryAccess.CanTransfer(machineTarget) || ProductionCycleDashboard.EquipmentBay(machineTarget, root).ReferenceKey() != target.ReferenceKey()) || target.IsInsertLocked() ||
            !GeneralHelper.MayPlayerInsertInto(target) || !GeneralHelper.MayOwnershipAcceptItem(root, target) ||
            !target.CheckInventorySlotStillValid(root, marker.itemGridShape, root.modifiedState) ||
            NativeOwnedIds().Overlaps(WorkroomItemCodec.Identities(record.Item)) || !WorkroomNativeContext.InventoryTransferAllowed() || !runtime.OperationValid) return false;
        var receipt = new NativePlacementReceipt(this, false, record, candidate, null, marker);
        nativePlacement = receipt; // Before delivery state publication and Accept.
        var next = State.Items.Select(item => item.Id == record.Id ? WorkroomStorageState.Copy(item, "delivery", "") : item).ToList();
        if (!PublishNative(receipt, NativeReplacement(receipt, next), 1) || !runtime.OperationValid) return false;
        receipt.Attempted = true;
        var result = WorkroomTransferProtocol.Deliver(() => marker.AcceptUnchecked(),
            () => IsPlaced(root, target, record.Item.Count) && GeneralHelper.IsItemOwned(root),
            () => root.parentInventory != null, error => Core.Log?.Warning("归还回调异常，回读归属：" + error.Message));
        if (!receipt.Current || !FinishNative(receipt)) return false;
        if (result != WorkroomTransferProtocol.DeliveryState.Delivered) return false;
        runtime.MarkProgress(); return true;
    }
    internal bool PlacementOwnsCandidate(WorkroomItemCodec.Candidate candidate) =>
        nativePlacement != null && ReferenceEquals(nativePlacement.Candidate, candidate);
}
