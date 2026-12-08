using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

// Only new-run gifts with no available permanent destination can create a claim.
internal static class StartingGiftClaims
{
    private const string Prefix = "pcexpansion.starting-gift.claim.";
    private static readonly string[] shopOnly = {
        HandbookIds.Assembly, HandbookIds.Server, HandbookIds.Machine, "satchel",
        ProductionCycleMachine.MillId, NpcItemDefinitions.ContactCardId,
        NpcItemDefinitions.ComputerSignId, "screwdriver", "wire_cutter"
    };

    internal static void Reserve(PlayerStore store, WorkroomItemCodec.Snapshot item)
    {
        if (Array.IndexOf(shopOnly, item.Identifier) < 0)
            throw new InvalidOperationException("赠品没有对应的领取位置：" + item.Identifier);
        var key = Prefix + item.Identifier;
        var data = store.modData ??= new Dictionary<string, string>();
        data.Add(key, ItemSnapshotCodec.WriteSnapshot(item).ToString(Newtonsoft.Json.Formatting.None));
    }

    private static IEnumerable<GameGridInventory> Targets(EmporiumEntry entry, string id)
    {
        yield return entry.invElement;
        if (entry.backInvinvElement != null) yield return entry.backInvinvElement;
        if (HandbookIds.IsNew(id) && entry.showcaseElement != null) yield return entry.showcaseElement;
    }

    internal static bool InShop(GameItem item, EmporiumEntry entry)
    {
        foreach (var target in Targets(entry, item.identifier))
            if (WorkroomStorage.Contains(target, item)) return true;
        return false;
    }

    internal static bool TryPlace(GameItem item, EmporiumEntry entry, Action checkOwner)
    {
        if (InShop(item, entry)) return true;
        if (item.parentInventory != null || item.parents != null && item.parents.Count != 0)
            throw new InvalidOperationException("赠品已进入其他位置，保留原物。");
        var hasWritableTarget = false;
        foreach (var target in Targets(entry, item.identifier))
        {
            if (target.IsInsertLocked() || !GeneralHelper.MayPlayerInsertInto(target))
                continue;
            hasWritableTarget = true;
            var marker = WorkroomStorage.PlayerDeliverySlot(item, target);
            if (marker == null) continue;
            checkOwner();
            try { marker.AcceptUnchecked(); }
            catch (Exception error)
            {
                checkOwner();
                if (!WorkroomStorage.Contains(target, item)) throw;
                Core.Log?.Warning("开局赠品回调异常，目标库存已接收原物：" + error.Message);
            }
            checkOwner();
            if (!WorkroomStorage.Contains(target, item))
                throw new InvalidOperationException("原生库存未确认接收开局赠品：" + item.identifier);
            return true;
        }
        checkOwner();
        if (InShop(item, entry)) return true;
        if (item.parentInventory != null || item.parents != null && item.parents.Count != 0)
            throw new InvalidOperationException("原生落位检查已移动开局赠品，保留原物。");
        if (!hasWritableTarget) throw new InvalidOperationException("开局赠品的目标库存全部禁止放入。");
        return false;
    }

    internal static bool Waiting(PlayerStore store)
    {
        if (store.modData == null) return false;
        foreach (var id in shopOnly)
            if (store.modData.ContainsKey(Prefix + id)) return true;
        return false;
    }

    // Check the saved pose against native grid masks before restoring an identity.
    // The actual handoff still needs the native item's slot and ownership checks.
    private static bool HasSpace(EmporiumEntry entry, WorkroomItemCodec.Snapshot snapshot)
    {
        var footprint = snapshot.Footprint;
        var shape = new GridShapeBuilder().SetData(footprint.Cells, footprint.Width);
        foreach (var grid in Targets(entry, snapshot.Identifier))
        {
            if (grid.IsInsertLocked() || !GeneralHelper.MayPlayerInsertInto(grid)) continue;
            var board = grid.inventoryShape;
            for (var y = board.minY; y <= board.maxY; y++)
                for (var x = board.minX; x <= board.maxX; x++)
                {
                    var pose = shape.SetPosition(x, y).Build();
                    if (pose.FullyIntersects(board, (cell, mask) => cell != 1 || mask == 0) &&
                        !grid.childItems.Any(other => pose.Intersects(other.modifiedShape ?? other.shape))) return true;
                }
        }
        return false;
    }

    internal static void TryClaim(WorkroomDriver driver)
    {
        var store = NativeGameAccess.ExistingStore;
        if (store == null || !Waiting(store) || !driver.Enabled || !driver.SaveSession.Current(store) ||
            !driver.Storage.State.Ready || !WorkroomNativeContext.InventoryTransferAllowed()) return;
        var entry = EmporiumEntry.Instance;
        if (entry?.invElement == null) return;
        var token = driver.SaveSession.SessionToken;
        void CheckOwner()
        {
            if (!ReferenceEquals(token, driver.SaveSession.SessionToken) || !driver.SaveSession.Current(store))
                throw new InvalidOperationException("开局赠品领取会话已改变。");
        }
        foreach (var id in shopOnly)
        {
            var key = Prefix + id;
            if (!store.modData.TryGetValue(key, out var raw)) continue;
            try
            {
                if (!driver.Storage.TryRunCommand(() =>
                {
                    CheckOwner();
                    var snapshot = ItemSnapshotCodec.ReadSnapshot(raw);
                    if (snapshot.Identifier != id || snapshot.Count != 1)
                        throw new InvalidOperationException("待领取开局赠品的身份与记录不符。");
                    if (!HasSpace(entry, snapshot)) return;

                    // Consume the claim before native callbacks. An uncertain handoff
                    // must not recreate this identity on a later open or save.
                    CheckOwner();
                    store.modData.Remove(key);
                    var candidate = WorkroomItemCodec.Restore(snapshot);
                    try
                    {
                        CheckOwner();
                        if (TryPlace(candidate.Root, entry, CheckOwner))
                        {
                            if (!GeneralHelper.IsItemOwned(candidate.Root))
                                throw new InvalidOperationException("待领赠品的归属未确认：" + id);
                            if (id == NpcItemDefinitions.ContactCardId) store.modData[AssemblerClients.UnlockKey] = "1";
                            return;
                        }
                    }
                    finally
                    {
                        if (candidate.SameOwner && candidate.Root.parentInventory == null &&
                            (candidate.Root.parents == null || candidate.Root.parents.Count == 0))
                            WorkroomItemCodec.Destroy(candidate);
                    }
                    CheckOwner();
                    if (!candidate.Cleaned) throw new InvalidOperationException("待领赠品的清理未确认，保留原物。");
                    store.modData.Add(key, raw);
                })) return;
            }
            catch (Exception error)
            {
                if (ReferenceEquals(token, driver.SaveSession.SessionToken)) driver.SaveSession.Failed("领取开局赠品 " + id, error);
                return;
            }
        }
        OperationNotices.Feedback(() => driver.Storage.NotifyText(Waiting(store)
            ? LanguageText.Get("starting_gift.claim_waiting") : LanguageText.Get("starting_gift.claim_received")));
    }
}
