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
        internal WorkroomStorageState.Record? Stored;
        internal bool Delivered;
    }
    private readonly WorkroomDriver driver;
    private readonly List<Gift> gifts = new();
    private PlayerStore? owner;
    private string run = "";
    private int slot;
    private bool complete, executing, initialSavePending;
    private StartingPerkRules.Plan? plan;
    private WorkroomStorageState.Document? overflow;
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
                if (gift.Stored != null)
                {
                    // Continue only this original candidate's cleanup; never manufacture a replacement.
                    WorkroomItemCodec.Destroy(gift.Cleanup!);
                    RequireOwner(store);
                    gift.Delivered = true;
                    continue;
                }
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
                var insertionBlocked = false;
                var isHandbook = HandbookIds.IsNew(gift.Definition.Identifier);
                var showcase = isHandbook ? entry.showcaseElement : null;
                bool Present() => At(item, main) || At(item, back) || At(item, showcase);
                void Place(GameGridInventory? inventory)
                {
                    if (inventory == null || Present()) return;
                    if (Attached(item)) throw new InvalidOperationException("开局赠品已进入未知位置，保留原物。");
                    if (inventory.IsInsertLocked() || !GeneralHelper.MayPlayerInsertInto(inventory))
                    { insertionBlocked = true; return; }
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
                    if (!Present()) Place(showcase);
                }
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
                if (!GeneralHelper.IsItemOwned(item))
                    throw new InvalidOperationException("开局赠品实际归属未确认，本次赠品交付结束。");
                if (!Present())
                {
                    if (insertionBlocked)
                        throw new InvalidOperationException("开局赠品目标库存禁止放入，本次赠品交付结束。");
                    // Handbooks are shop-only. If none fits, the assembler can sell it later.
                    if (!isHandbook)
                    {
                        // The native first save has not allocated a run/slot yet. Retain the
                        // full original snapshot until its candidate is definitely cleaned,
                        // then include the box records in that same initial native save.
                        var snapshot = WorkroomItemCodec.Capture(item);
                        RequireOwner(store);
                        overflow ??= new WorkroomStorageState.Document();
                        gift.Stored = new WorkroomStorageState.Record { Item = snapshot };
                        overflow.Items.Add(gift.Stored);
                    }
                    WorkroomItemCodec.Destroy(gift.Cleanup!);
                    RequireOwner(store);
                    gift.Delivered = true;
                    continue;
                }
                gift.Delivered = true;
            }
            store.modData ??= new Dictionary<string, string>();
            if (overflow != null)
            {
                var raw = StorageDocumentCodec.WriteDocument(overflow, WorkroomStorageState.ValidateFormal)
                    .ToString(Newtonsoft.Json.Formatting.None);
                if (store.modData.TryGetValue(WorkroomStorageState.SaveKey, out var existing) && existing != raw)
                    throw new InvalidOperationException("新档储物记录与开局赠品冲突，本次赠品交付结束并保留原记录。");
                store.modData[WorkroomStorageState.SaveKey] = raw;
            }
            if (plan.UnlockAssembler) store.modData[AssemblerClients.UnlockKey] = "1";
            store.modData[AwardKey] = "1";
            complete = true;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("开局特性赠品交付未完成。", ex);
        }
        finally { executing = false; }
    }

    internal void PrepareInitialSave(PlayerStore store)
    {
        RequireOwner(store);
        // Initial Prefix prepares only this gift plan; native saving is not conditional on it.
        if (plan == null || !complete || executing)
            throw new InvalidOperationException("开局特性赠品未全部完成，本次附加赠品准备结束。");
        if (initialSavePending) throw new InvalidOperationException("开局首次保存正在进行。");
        initialSavePending = true;
    }

    internal void BindInitialSave(PlayerStore store)
    {
        // Only native InitialSave may allocate slot/run between these two entries.
        RequireOwner(store, assigningIdentity: true);
        if (!initialSavePending || plan == null || !complete || executing ||
            store.saveSlotId < 0 || string.IsNullOrEmpty(store.runID))
            throw new InvalidOperationException("开局赠品尚未就绪，不能绑定其附加记录。");
        if (plan.EnableServerRoom)
        {
            var document = ServerRoomState.New(store.runID, store.saveSlotId);
            document.Enabled = true;
            var raw = ServerRoomStateCodec.Serialize(document);
            store.modData ??= new Dictionary<string, string>();
            if (store.modData.ContainsKey(ServerRoomStateCodec.SaveKey) && store.modData[ServerRoomStateCodec.SaveKey] != raw)
                throw new InvalidOperationException("新档机房记录与开局赠品冲突，保留原记录。");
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
                if (entry != null && (At(item, entry.invElement) || At(item, entry.backInvinvElement) ||
                    HandbookIds.IsNew(gift.Definition.Identifier) && At(item, entry.showcaseElement)) &&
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
        owner = null; plan = null; overflow = null; run = "";
        slot = 0; complete = initialSavePending = false;
    }
    internal void Release() => SessionLeaving();
}
