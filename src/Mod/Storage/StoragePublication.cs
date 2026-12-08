using System;
using System.Collections.Generic;
using PCExpansion.FormalR02;
using PCExpansion.Logic.Workroom;

namespace PCExpansion
{
    // The receipt retains the original and published custody documents for
    // observation. Only its after-image can be published through the original writer.
    internal sealed class FormalStoragePublication
    {
        internal readonly WorkroomStorage Inventory;
        internal readonly FormalStorage Writer;
        internal readonly PlayerStore Owner;
        internal readonly string Run;
        internal readonly int Slot;
        internal readonly long Epoch;
        internal readonly WorkroomStorageState.Document BeforeDocument, AfterDocument;
        internal long WriterRevision;
        internal bool AppliedAfter { get; set; }

        internal FormalStoragePublication(WorkroomStorage inventory, FormalStorage writer, PlayerStore owner, long epoch,
            long revision, WorkroomStorageState.Document beforeDocument,
            WorkroomStorageState.Document afterDocument)
        {
            Inventory = inventory; Writer = writer; Owner = owner; Run = owner.runID; Slot = owner.saveSlotId;
            Epoch = epoch; WriterRevision = revision;
            BeforeDocument = beforeDocument; AfterDocument = afterDocument;
        }
    }

    internal sealed partial class WorkroomStorage
    {
        internal FormalStoragePublication PrepareExternalReplacement(
            IReadOnlyList<WorkroomStorageState.Record> next, long epoch, long revision) =>
            State.PrepareExternalReplacement(next, epoch, revision);

        internal FormalStoragePublication PrepareExternalCollectionReplacement(
            IReadOnlyList<WorkroomStorageState.Record> next, CollectionLedger.Document collection, long epoch, long revision) =>
            State.PrepareExternalCollectionReplacement(next, collection, epoch, revision);

        internal void CommitExternalPublication(FormalStoragePublication proof)
        {
            if (!ReferenceEquals(proof.Inventory, this) || !SessionMatches(proof.Owner) || State.Epoch != proof.Epoch)
                throw new InvalidOperationException("跨模块储物凭据不属于当前会话。");
            Writer.ApplyExternalPublication(proof);
        }

        internal void ApplyExternalPublication(FormalStoragePublication proof)
        {
            CommitExternalPublication(proof);
            State.RefreshExternalPublication();
        }

        // The detached original belongs to this command until the writer selects its after-image.
        // Retire it before refreshed storage observers can act on the new reward.
        internal void ApplyWithDetachedOriginal(FormalStoragePublication proof, WorkroomItemCodec.Candidate original)
        {
            try { CommitExternalPublication(proof); }
            finally
            {
                if (InspectForwardPublication(proof) == CashRepairOutcome.Committed)
                {
                    try { WorkroomItemCodec.Destroy(original); }
                    finally
                    {
                        if (State.Epoch == proof.Epoch && SessionMatches(proof.Owner)) State.RefreshExternalPublication();
                    }
                }
            }
        }

        // Forward-only cash recovery observes the actual writer image, even if
        // CommitManaged threw before the forward-completion bookkeeping advanced.
        internal CashRepairOutcome InspectForwardPublication(FormalStoragePublication proof)
        {
            if (!ReferenceEquals(proof.Inventory, this) || !ReferenceEquals(Writer, proof.Writer) || !SessionMatches(proof.Owner) ||
                State.Epoch != proof.Epoch)
                return CashRepairOutcome.Unknown;
            return proof.Writer.InspectForwardPublication(proof);
        }
    }

    internal sealed partial class WorkroomStorageState
    {
        internal FormalStoragePublication PrepareExternalReplacement(
            IReadOnlyList<Record> next, long epoch, long revision)
        {
            ValidatePersisted();
            if (Epoch != epoch || Revision != revision)
                throw new InvalidOperationException("跨模块储物候选已过期。");
            var plan = NewPlan(next, CollectionBindingsChanged(next) ? CollectionStateCodec.Rebind(Collection, next) : null);
            return BoundWriter.PrepareExternalPublication(plan, epoch, backendRevision, storage);
        }

        // Material repair publishes the returned original unit and repaired
        // collection progress in this same immutable after-image.
        internal FormalStoragePublication PrepareExternalCollectionReplacement(
            IReadOnlyList<Record> next, CollectionLedger.Document collection, long epoch, long revision)
        {
            ValidatePersisted();
            if (Epoch != epoch || Revision != revision)
                throw new InvalidOperationException("材料维修候选已过期。");
            CollectionStateCodec.ValidateHistory(Collection, collection);
            var plan = NewPlan(next, collection);
            return BoundWriter.PrepareExternalPublication(plan, epoch, backendRevision, storage);
        }

        internal void RegisterCollectionsForSave(CollectionLedger.Document collection, long epoch, long revision)
        {
            var proof = PrepareExternalCollectionReplacement(Items, collection, epoch, revision);
            bool CurrentPublication() => proof.AppliedAfter && SameOwner() && Epoch == proof.Epoch &&
                ReferenceEquals(writer, proof.Writer) && proof.Writer.Revision == proof.WriterRevision &&
                backendRevision == proof.WriterRevision && ReferenceEquals(document, proof.AfterDocument) &&
                proof.Writer.IsManagedView(proof.AfterDocument);
            try
            {
                storage.ApplyExternalPublication(proof);
                if (CurrentPublication()) BusinessRuntime.Wake();
            }
            catch (Exception error) when (CurrentPublication())
            {
                Core.Log?.Warning("收藏首次登记已发布，保存时通知失败：" + error);
                return;
            }
            if (!CurrentPublication()) throw new InvalidOperationException("收藏登记通知期间会话或储物记录变化。");
        }

        // Completion is admitted by the actual Storage receipt, never by a
        // caller-supplied "ignore pending" flag. Other reservations stay sealed.
        internal FormalStoragePublication PreparePlacementCompletion(
            IReadOnlyList<Record> next, CollectionLedger.Document? collection, long epoch, long revision, object ticket)
        {
            ValidatePersisted();
            if (Epoch != epoch || Revision != revision)
                throw new InvalidOperationException("原生交接完成候选已过期。");
            if (collection != null) CollectionStateCodec.ValidateHistory(Collection, collection);
            else if (CollectionBindingsChanged(next)) collection = CollectionStateCodec.Rebind(Collection, next);
            var plan = NewPlan(next, collection);
            return BoundWriter.PreparePlacementPublication(plan, epoch, backendRevision, ticket, storage);
        }

        // A changed publication advances the writer revision. Re-selecting the
        // already published image must not create another derived revision.
        internal void RefreshExternalPublication() => Refresh();
    }
}

namespace PCExpansion.FormalR02
{
    internal sealed partial class FormalStorage
    {
        internal PCExpansion.FormalStoragePublication PrepareExternalPublication(
            PCExpansion.WorkroomStorageState.Document next, long epoch, long revision, PCExpansion.WorkroomStorage inventory)
        {
            Require();
            if (Pending || Revision != revision)
                throw new InvalidOperationException("已有未决保管或储物版本变化。");
            var before = ManagedView();
            PCExpansion.StorageDocumentCodec.ValidatePlan(next, before);
            return new PCExpansion.FormalStoragePublication(inventory, this, owner!, epoch, Revision,
                before, next);
        }

        internal PCExpansion.FormalStoragePublication PreparePlacementPublication(
            PCExpansion.WorkroomStorageState.Document next, long epoch, long revision, object ticket, PCExpansion.WorkroomStorage inventory)
        {
            Require();
            var before = ManagedView();
            if (Revision != revision ||
                epoch != inventory.State.Epoch ||
                !inventory.OwnsPlacementCompletion(ticket, this, before))
                throw new InvalidOperationException("原生交接完成凭据或储物版本不匹配。");
            PCExpansion.StorageDocumentCodec.ValidatePlan(next, before);
            return new PCExpansion.FormalStoragePublication(inventory, this, owner!, epoch, Revision, before, next);
        }

        private void RequirePublication(PCExpansion.FormalStoragePublication proof)
        {
            if (!ReferenceEquals(proof.Writer, this) || !ReferenceEquals(proof.Owner, owner) ||
                !(NativeSaveHooks.Active?.Current(proof.Owner) == true) || proof.Owner.runID != proof.Run ||
                proof.Owner.saveSlotId != proof.Slot || Revision != proof.WriterRevision)
                throw new InvalidOperationException("储物发布凭据、会话或版本不匹配。");
            if (!IsManagedView(proof.AppliedAfter ? proof.AfterDocument : proof.BeforeDocument))
                throw new InvalidOperationException("当前储物状态不属于本笔事务，保留凭据。");
        }

        internal void ApplyExternalPublication(PCExpansion.FormalStoragePublication proof)
        {
            RequirePublication(proof);
            if (!IsManagedView(proof.AfterDocument)) CommitManaged(proof.AfterDocument);
            proof.WriterRevision = Revision;
            proof.AppliedAfter = true;
        }

        internal CashRepairOutcome InspectForwardPublication(PCExpansion.FormalStoragePublication proof)
        {
            if (!ReferenceEquals(proof.Writer, this) || !ReferenceEquals(proof.Owner, owner) ||
                run != proof.Run || slot != proof.Slot ||
                proof.Owner.runID != proof.Run || proof.Owner.saveSlotId != proof.Slot)
                return CashRepairOutcome.Unknown;
            if (ReferenceEquals(managedView, proof.AfterDocument)) return CashRepairOutcome.Committed;
            if (ReferenceEquals(managedView, proof.BeforeDocument)) return CashRepairOutcome.NotCommitted;
            return CashRepairOutcome.Unknown;
        }

    }
}
