using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.FormalR02;
using PCExpansion.Logic.Collection;
using PCExpansion.Logic.Workroom;
using PCExpansion.Presentation.Collection;

namespace PCExpansion;

internal sealed class CollectionRewardContext
{
    internal readonly PlayerStore Owner;
    internal readonly FormalStorage Writer;
    internal readonly string Run;
    internal readonly int Slot;
    internal readonly long Epoch;
    internal CollectionRewardContext(PlayerStore owner, FormalStorage writer, long epoch)
    { Owner = owner; Writer = writer; Run = owner.runID; Slot = owner.saveSlotId; Epoch = epoch; }
}
internal enum RewardNativePresence { Detached, Placed, Unknown }

// Native allocation, geometry and custody reads are the varying capabilities.
// The actual ledger builders and writer publication are shared with storage.
internal sealed class CollectionRewardAdapter
{
    private readonly WorkroomDriver driver;
    internal CollectionRewardAdapter(WorkroomDriver driver) { this.driver = driver; }
    internal WorkroomStorageState State => driver.Storage.State;
    internal CollectionRewardContext? ReadContext()
    {
        var owner = NativeGameAccess.ExistingStore;
        return owner != null && driver.Enabled && State.Ready && driver.Storage.SessionMatches(owner)
            ? new CollectionRewardContext(owner, driver.Storage.Writer, State.Epoch) : null;
    }
    internal bool IsCurrent(CollectionRewardContext context) =>
        ReferenceEquals(WorkroomDriver.Current, driver) && driver.Enabled &&
        ReferenceEquals(NativeGameAccess.ExistingStore, context.Owner) && context.Owner.runID == context.Run &&
        context.Owner.saveSlotId == context.Slot && State.Epoch == context.Epoch &&
        ReferenceEquals(driver.Storage.Writer, context.Writer) && driver.Storage.SessionMatches(context.Owner);

    internal bool TryRun(object lease, Action action) =>
        driver.Storage.TryRunCollectionReward(driver.CollectionRewards, lease, action);
    internal CollectionLedger.Entry? Entry(string typeId) => State.Collection.Entries.Find(entry => entry.TypeId == typeId);
    internal WorkroomStorageState.Record? Record(string id) => State.Find(id);
    internal FormalStoragePublication Reserve(CollectionRewardContext context, string type, string source, bool broken) =>
        Prepare(context, State.Items, CollectionLedger.Reserve(State.Collection, type, source, broken ? "broken" : "intact"));
    internal FormalStoragePublication Attach(CollectionRewardContext context, string type, string source, WorkroomStorageState.Record record) =>
        Prepare(context, State.Items.Concat(new[] { record }).ToList(),
            CollectionLedger.AttachPending(State.Collection, type, source, record.Item.Nodes[0].UniqueId, record.Id));
    internal FormalStoragePublication Box(CollectionRewardContext context, string type, string source, WorkroomStorageState.Record record) =>
        Prepare(context, State.Items.Select(item => item.Id == record.Id ? WorkroomStorageState.Copy(record, "box", "") : item).ToList(),
            CollectionLedger.Acquire(State.Collection, type, source, record.Item.Nodes[0].UniqueId, record.Id));
    private FormalStoragePublication Prepare(CollectionRewardContext context, IReadOnlyList<WorkroomStorageState.Record> records, CollectionLedger.Document ledger)
    {
        RequireCurrent(context);
        return driver.Storage.PrepareExternalCollectionReplacement(records, ledger, context.Epoch, State.Revision);
    }
    internal FormalStoragePublication Transferred(CollectionRewardContext context, string recordId, GameItem root)
    {
        RequireCurrent(context);
        // This contains the real post-native Capture/identity/condition check.
        return State.PrepareTransferredRemoval(recordId, root);
    }
    internal void Apply(FormalStoragePublication proof) => driver.Storage.ApplyExternalPublication(proof);
    internal CashRepairOutcome Inspect(CollectionRewardContext context, FormalStoragePublication proof)
    {
        if (!IsCurrent(context)) return CashRepairOutcome.Unknown;
        var result = driver.Storage.InspectForwardPublication(proof);
        return IsCurrent(context) ? result : CashRepairOutcome.Unknown;
    }
    internal void Refresh(CollectionRewardContext context)
    { RequireCurrent(context); State.RefreshExternalPublication(); }

    internal WorkroomItemCodec.Candidate CreateNew(string identifier)
    {
        var candidate = new WorkroomItemCodec.Candidate();
        var root = ItemSetup.CreateNew(identifier);
        candidate.Root = root; candidate.Nodes = new() { root };
        return candidate;
    }
    internal WorkroomItemCodec.Snapshot Capture(WorkroomItemCodec.Candidate candidate)
    {
        var snapshot = WorkroomItemCodec.Capture(candidate.Root, out var nodes);
        candidate.Nodes = nodes; return snapshot;
    }
    internal WorkroomItemCodec.Candidate Restore(WorkroomItemCodec.Snapshot snapshot) => WorkroomItemCodec.Restore(snapshot);
    internal void Destroy(WorkroomItemCodec.Candidate candidate) => WorkroomItemCodec.Destroy(candidate);
    internal void RetryCleanup() => driver.Storage.RecoverCandidateCleanup();
    internal bool CleanupPending => driver.Storage.CandidateCleanupPending;
    internal bool IdentityExists(WorkroomItemCodec.Snapshot snapshot) =>
        WorkroomItemCodec.Identities(snapshot).Any(StoryItemIdentity.Owned().Contains);
    internal GameGridInventory? Counter() => EmporiumEntry.Instance?.backInvinvElement;
    internal GameGridInventory? QuestDesk() => EmporiumEntry.Instance?.backInvinvElement;
    internal void QuestDeskUnavailable() => driver.Storage.NotifyText(LanguageText.Get("quest.desk.unavailable"));
    internal GameGridInventory? ScavengingInventory()
    {
        var map = MapUIManager.Instance;
        return map != null && map.isOutside && !map.Native().inTransit &&
            map.scavengingScene != null && map.scavengingScene.activeInHierarchy
            ? EmporiumEntry.Instance?.afterhourInventory : null;
    }
    internal bool CounterReady() => WorkroomNativeContext.InventoryTransferAllowed();
    internal bool CanInsert(GameGridInventory target) => !target.IsInsertLocked() && GeneralHelper.MayPlayerInsertInto(target);
    internal bool Fits(GameGridInventory target, WorkroomItemCodec.Snapshot snapshot)
    {
        if (snapshot.Count != 1 || !snapshot.Footprint.Cells.All(cell => cell != 0))
            throw new InvalidOperationException("收藏交付形状不符合单件实心合同。");
        return NativeInventoryAccess.TryPlanBatch(new[] { target }, new[] { snapshot }, out _, out _);
    }
    internal SlotMarker? Marker(GameGridInventory target, WorkroomItemCodec.Candidate candidate, WorkroomItemCodec.Snapshot snapshot, bool allowRotation = false)
    {
        var root = candidate.Root;
        var marker = target.TryFindOneValidInventorySlot(root, !allowRotation);
        return marker != null && marker.inventory != null && marker.inventory.ReferenceKey() == target.ReferenceKey() &&
            marker.targetItem == null && marker.numTransfer == snapshot.Count && marker.IsValid() &&
            GeneralHelper.MayOwnershipAcceptItem(root, target) &&
            target.CheckInventorySlotStillValid(root, marker.itemGridShape, root.modifiedState) ? marker : null;
    }
    internal void OwnQuestReward(WorkroomItemCodec.Candidate candidate)
    {
        if (!GeneralHelper.IsItemOwned(candidate.Root)) GeneralHelper.SetItemOwned(candidate.Root, true);
    }
    internal void Accept(SlotMarker marker) => marker.AcceptUnchecked();
    internal void Expel(GameInventory source, GameItem root) => source.Expel(root);
    internal RewardNativePresence Observe(WorkroomItemCodec.Candidate candidate, GameGridInventory? target)
    {
        if (!candidate.SameOwner || candidate.Cleaned) return RewardNativePresence.Unknown;
        var root = candidate.Root;
        var parent = root.parentInventory;
        if (parent != null)
            return WorkroomStorage.Contains(parent, root) && GeneralHelper.IsItemOwned(root)
                ? RewardNativePresence.Placed : RewardNativePresence.Unknown;
        // A null parent alone is not proof of a no-op: an accept/expel callback
        // may have changed only one side of the native graph.
        if (target != null && target.childItems.Any(item => item != null && item.ReferenceKey() == root.ReferenceKey()))
            return RewardNativePresence.Unknown;
        return WorkroomStorage.OwnedRoots().Any(item => item.ReferenceKey() == root.ReferenceKey())
            ? RewardNativePresence.Unknown : RewardNativePresence.Detached;
    }
    internal bool OnGround(GameItem root, GameGridInventory ground)
    {
        for (var inventory = root.parentInventory; inventory != null; inventory = inventory.GetParentItem()?.parentInventory)
            if (inventory.ReferenceKey() == ground.ReferenceKey()) return true;
        return false;
    }
    internal void RequireCurrent(CollectionRewardContext context)
    {
        if (!IsCurrent(context)) throw new InvalidOperationException("收藏奖励会话变化，保留原实物及履约凭据。");
    }
    internal void Notify(string typeId, RewardChannel channel, bool boxed)
    {
        var name = LanguageText.Get("collection." + typeId.Substring(CollectionProgress.Prefix.Length) + ".name");
        var key = CollectionRewardPresentation.CompletionKey(channel == RewardChannel.Scavenging, channel == RewardChannel.Storage, boxed);
        OperationNotices.Show(LanguageText.Get(key, name), allowNativeFallback: false);
    }
    internal void NoSpace(string typeId)
    {
        var name = LanguageText.Get("collection." + typeId.Substring(CollectionProgress.Prefix.Length) + ".name");
        OperationNotices.Show(LanguageText.Get("collection.acquisition.scavenge_full", name), allowNativeFallback: false);
    }
    internal void Report(string phase, Exception error)
    { try { Core.Log?.Error("收藏奖励 " + phase + "：" + error); } catch { } }
}
