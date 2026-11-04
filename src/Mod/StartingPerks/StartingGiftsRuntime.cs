using System;
using System.Collections.Generic;
using PCExpansion.FormalR02;
using PCExpansion.Logic.StartingPerks;

namespace PCExpansion;

/// <summary>Owns only the native new-run window, before ordinary storage admission.</summary>
internal sealed class StartingGiftsRuntime
{
    private const string AwardKey = "pcexpansion.starting-perks.awarded";
    private sealed class Gift
    {
        internal StartingPerkRules.Gift Definition;
        internal GameItem? Item;
        internal WorkroomItemCodec.Candidate? Cleanup;
        internal bool Delivered;
    }
    private readonly WorkroomDriver driver;
    private readonly List<Gift> gifts = new();
    private PlayerStore? owner;
    private string run = "";
    private int slot;
    private bool complete, executing, initialSavePending;
    private StartingPerkRules.Plan? plan;
    internal StartingGiftsRuntime(WorkroomDriver driver) { this.driver = driver; }
    internal bool Pending => owner != null && (!complete || executing);

    internal void BeginNew(PlayerStore store)
    {
        if (owner != null || executing) throw new InvalidOperationException("开局赠品原会话尚未结束。");
        if (!ReferenceEquals(WorkroomDriver.Current, driver) || !PlayerStore.HasInstance ||
            !ReferenceEquals(PlayerStore.Instance, store) || NewGameData.Instance == null ||
            NewGameData.Instance.saveSlot != -1 || store.saveSlotId != -1 || !string.IsNullOrEmpty(store.runID))
            throw new InvalidOperationException("开局赠品缺少原生新档请求。");
        owner = store;
        slot = store.saveSlotId;
        run = store.runID;
    }

    private void RequireOwner(PlayerStore store, bool assigningIdentity = false)
    {
        if (!ReferenceEquals(WorkroomDriver.Current, driver) || !ReferenceEquals(owner, store) ||
            !PlayerStore.HasInstance || !ReferenceEquals(PlayerStore.Instance, store) ||
            !assigningIdentity && (store.saveSlotId != slot || store.runID != run))
            throw new InvalidOperationException("开局赠品会话已改变。");
    }

    private static bool At(GameItem item, GameGridInventory? inventory)
    {
        if (inventory == null || !ReferenceEquals(item.parentInventory, inventory)) return false;
        foreach (var child in inventory.childItems) if (ReferenceEquals(child, item)) return true;
        return false;
    }

    private static bool Attached(GameItem item) =>
        item.parentInventory != null || item.parents != null && item.parents.Count != 0;

    private static List<GameItem> CollectNodes(GameItem root)
    {
        var result = new List<GameItem>();
        var visited = new List<GraphNodeStorage>();
        var pending = new Stack<GraphNodeStorage>(); pending.Push((GraphNodeStorage)root);
        while (pending.Count != 0)
        {
            var node = pending.Pop();
            var seen = false;
            foreach (var previous in visited) if (ReferenceEquals(previous, node)) { seen = true; break; }
            if (seen) continue;
            visited.Add(node);
            if (visited.Count > 4096) throw new InvalidOperationException("开局赠品子图异常，停止清理并保留实体。");
            if (node is GameItem item) result.Add(item);
            if (node.children != null) foreach (var child in node.children) if (child != null) pending.Push(child);
        }
        return result;
    }

    internal void HandleNewGame()
    {
        // LoadGame never opens this window. No formal Storage.Ready/run is required here.
        if (owner == null || complete || executing) return;
        var store = owner;
        RequireOwner(store);
        executing = true;
        try
        {
            if (plan == null)
            {
                plan = new StartingPerkRules.Plan(
                    StartingPerks.Has(store, StartingPerks.ComputerApprentice),
                    StartingPerks.Has(store, StartingPerks.CryptoExpert),
                    ComponentRepair.GetRepairMaterialIds());
                foreach (var definition in plan.Gifts) gifts.Add(new Gift { Definition = definition });
            }
            if (gifts.Count == 0) { complete = true; return; }
            var entry = EmporiumEntry.Instance ?? throw new InvalidOperationException("原版库存尚未就绪。");
            var main = entry.invElement ?? throw new InvalidOperationException("原版主库存尚未就绪。");
            var back = entry.backInvinvElement;
            foreach (var gift in gifts)
            {
                if (gift.Delivered) continue;
                if (gift.Cleanup?.Cleaned == true)
                    throw new InvalidOperationException("开局赠品已按退役请求清理，不能重新发放。");
                if (gift.Item == null)
                {
                    // Retain the creation-time custodian before invoking an actual factory.
                    gift.Cleanup ??= new WorkroomItemCodec.Candidate(new NativeItemCodec.Candidate(store));
                    gift.Item = gift.Definition.RepairMaterial
                        ? DirectoryMaster.Item(gift.Definition.Identifier, true)
                        : ItemSetup.CreateNew(gift.Definition.Identifier);
                    var created = gift.Item ?? throw new InvalidOperationException("找不到开局材料：" + gift.Definition.Identifier);
                    gift.Cleanup.Root = created;
                    RequireOwner(store);
                    gift.Cleanup.Nodes = CollectNodes(created);
                    if (gift.Definition.RepairMaterial) created.unitCount = 1;
                }
                var item = gift.Item;
                RequireOwner(store);
                bool Present() => At(item, main) || At(item, back);
                void Place(GameGridInventory? inventory)
                {
                    if (inventory == null || Present()) return;
                    if (Attached(item)) throw new InvalidOperationException("开局赠品已进入未知位置，保留原物。");
                    if (inventory.IsInsertLocked() || !GeneralHelper.MayPlayerInsertInto(inventory)) return;
                    // An empty-slot marker preserves this gift's identity instead of merging it.
                    var marker = WorkroomStorage.PlayerDeliverySlot(item, inventory);
                    if (marker == null) return;
                    try { marker.AcceptUnchecked(); }
                    catch (Exception ex)
                    {
                        if (!Present()) throw;
                        Core.Log?.Warning("开局赠品交接回调异常，实际库存已接收原物：" + ex.Message);
                    }
                    RequireOwner(store);
                }
                if (!Present())
                {
                    if (Attached(item)) throw new InvalidOperationException("开局赠品已进入未知位置，保留物品并停止发放。");
                    if (item.unitCount != 1) throw new InvalidOperationException("开局赠品必须是一个完整物件。");
                    Place(main);
                    if (!Present()) Place(back);
                }
                if (!Present()) throw new InvalidOperationException("原版库存空间不足，开局赠品尚未全部入库；初始保存已停止。");
                // A previous failed SetOwned may be completed on this same attached item.
                if (!GeneralHelper.IsItemOwned(item))
                {
                    try { GeneralHelper.SetItemOwned(item, true); }
                    catch (Exception ex)
                    {
                        if (!GeneralHelper.IsItemOwned(item)) throw;
                        Core.Log?.Warning("开局赠品归属回调异常，回读已确认玩家所有：" + ex.Message);
                    }
                }
                RequireOwner(store);
                if (!Present() || !GeneralHelper.IsItemOwned(item))
                    throw new InvalidOperationException("开局赠品实际归属未确认，停止初始保存。");
                gift.Delivered = true;
            }
            store.modData ??= new Dictionary<string, string>();
            if (plan.UnlockAssembler) store.modData[AssemblerClients.UnlockKey] = "1";
            store.modData[AwardKey] = "1";
            complete = true;
        }
        catch (Exception ex)
        {
            Core.Log?.Error("开局特性赠品未完成，禁止初始保存：" + ex.Message);
            throw;
        }
        finally { executing = false; }
    }

    internal void PrepareInitialSave(PlayerStore store)
    {
        RequireOwner(store);
        // Initial Prefix already handled gifts before its TransactionsReady check.
        if (plan == null || !complete || executing)
            throw new InvalidOperationException("开局特性赠品未全部完成，不能建立初始存档。");
        if (initialSavePending) throw new InvalidOperationException("开局首次保存正在进行。");
        initialSavePending = true;
    }

    internal void BindInitialSave(PlayerStore store)
    {
        // Only native InitialSave may allocate slot/run between these two entries.
        RequireOwner(store, assigningIdentity: true);
        if (!initialSavePending || plan == null || !complete || executing ||
            store.saveSlotId < 0 || string.IsNullOrEmpty(store.runID))
            throw new InvalidOperationException("开局首次保存尚未就绪，不能绑定新档。");
        if (plan.EnableServerRoom)
        {
            var document = ServerRoomState.New(store.runID, store.saveSlotId);
            document.Enabled = true;
            var raw = ServerRoomStateCodec.Serialize(document);
            store.modData ??= new Dictionary<string, string>();
            if (store.modData.ContainsKey(ServerRoomStateCodec.SaveKey) && store.modData[ServerRoomStateCodec.SaveKey] != raw)
                throw new InvalidOperationException("新档机房记录已存在且不符合开局赠品，停止初始保存。");
            store.modData[ServerRoomStateCodec.SaveKey] = raw;
        }
        run = store.runID;
        slot = store.saveSlotId;
        initialSavePending = false;
    }

    internal void PrepareRelease()
    {
        if (executing) throw new InvalidOperationException("开局赠品发放中不能切换会话。");
        foreach (var gift in gifts)
        {
            if (gift.Delivered || gift.Item == null || gift.Cleanup?.Cleaned == true) continue;
            RequireOwner(owner!);
            var item = gift.Item;
            if (Attached(item))
            {
                var entry = EmporiumEntry.Instance;
                if (entry != null && (At(item, entry.invElement) || At(item, entry.backInvinvElement)) &&
                    GeneralHelper.IsItemOwned(item))
                {
                    gift.Delivered = true;
                    continue;
                }
                throw new InvalidOperationException("开局赠品实际归属未确认，保留原物与清理凭据。");
            }
            var candidate = gift.Cleanup ?? throw new InvalidOperationException("开局赠品清理凭据缺失。");
            candidate.Nodes = CollectNodes(item);
            WorkroomItemCodec.Destroy(candidate);
        }
    }

    // The lifecycle caller has already completed PrepareRelease and all other cleanup.
    // Ending the window must not attempt native cleanup a second time.
    internal void SessionLeaving()
    {
        gifts.Clear();
        owner = null; plan = null; run = "";
        slot = 0; complete = initialSavePending = false;
    }
    internal void Release() => SessionLeaving();
}
