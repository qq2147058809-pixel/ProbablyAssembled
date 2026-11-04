using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

internal sealed partial class WorkroomStorage
{
    private sealed class BatchReceipt
    {
        private readonly WorkroomStorage inventory;
        internal readonly PCExpansion.FormalR02.FormalStorage Writer;
        internal readonly PlayerStore Owner;
        internal readonly string Run;
        internal readonly int Slot;
        internal readonly long Epoch;
        internal readonly List<PreparedStore> Items;
        internal WorkroomStorageState.Document? ReservationAfter;
        internal FormalStoragePublication? Proof;
        internal int Phase, AfterPhase;
        internal BatchReceipt(WorkroomStorage inventory, IEnumerable<PreparedStore> items)
        {
            this.inventory = inventory; Writer = inventory.Writer;
            Owner = NativeGameAccess.ExistingStore ?? throw new InvalidOperationException("批存没有原会话。");
            Run = Owner.runID; Slot = Owner.saveSlotId; Epoch = inventory.State.Epoch; Items = items.ToList();
        }
        internal bool Current => ReferenceEquals(inventory.Writer, Writer) && inventory.SessionMatches(Owner) &&
            Owner.runID == Run && Owner.saveSlotId == Slot && inventory.State.Epoch == Epoch;
    }
    private BatchReceipt? batchCustody;

    private bool InspectBatch(BatchReceipt receipt)
    {
        if (!receipt.Current) return false;
        if (receipt.Proof == null) return true;
        var proof = receipt.Proof;
        var observed = InspectForwardPublication(proof);
        if (observed == CashRepairOutcome.Unknown) return false;
        receipt.Proof = null;
        if (observed != CashRepairOutcome.Committed) return false;
        if (receipt.AfterPhase == 1) receipt.ReservationAfter = proof.AfterDocument;
        receipt.Phase = receipt.AfterPhase;
        State.RefreshExternalPublication();
        return true;
    }
    private bool PublishBatch(BatchReceipt receipt, FormalStoragePublication proof, int afterPhase)
    {
        receipt.Proof = proof; receipt.AfterPhase = afterPhase;
        try { ApplyExternalPublication(proof); }
        catch (Exception failure) { Core.Log?.Warning("批存发布原凭据待确认：" + failure.Message); }
        return InspectBatch(receipt);
    }
    private bool FinishBatchCustody(BatchReceipt receipt)
    {
        if (!InspectBatch(receipt)) return false;
        if (receipt.Phase == 0)
        {
            // The reservation never published, so none of these original
            // sources was attempted or acquired by this custodian.
            batchCustody = null;
            return true;
        }
        if (receipt.Phase == 3)
        {
            State.RefreshExternalPublication();
            batchCustody = null;
            return true;
        }
        var kept = new HashSet<string>(StringComparer.Ordinal);
        var removed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in receipt.Items)
        {
            if (!entry.Attempted) { removed.Add(entry.Record.Id); continue; }
            var candidate = entry.Candidate;
            if (!candidate.Cleaned)
            {
                var root = candidate.Root;
                var parent = root.parentInventory;
                // Installed Expel removes the source list entry before it
                // clears parent; any failed parent read keeps this exact ticket.
                if (parent != null)
                {
                    if (!Contains(parent, root)) return false;
                    removed.Add(entry.Record.Id);
                    continue;
                }
                WorkroomItemCodec.Destroy(candidate);
                if (!receipt.Current) return false;
            }
            kept.Add(entry.Record.Id);
        }
        var next = State.Items.Where(record => !removed.Contains(record.Id)).Select(record =>
            kept.Contains(record.Id) ? WorkroomStorageState.Copy(record, "box", "") : record).ToList();
        return PublishBatch(receipt,
            State.PreparePlacementCompletion(next, null, State.Epoch, State.Revision, receipt), 3) &&
            FinishBatchCustody(receipt);
    }
}
