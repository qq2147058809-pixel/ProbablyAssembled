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
    private WorkroomStorageState.Document? overflow;
    internal StartingGiftsRuntime(WorkroomDriver driver) { this.driver = driver; }
    internal bool Executing => executing;
    private bool interrupted;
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
        var token = driver.SaveSession.SessionToken;
        executing = true;
        WorkroomItemCodec.Candidate? looseGift = null;
        try
        {
            if (plan == null)
            {
                plan = new StartingPerkRules.Plan(
                    StartingMerchant.IsSelected(store),
                    StartingPerks.Has(store, StartingPerks.ComputerApprentice),
                    StartingPerks.Has(store, StartingPerks.CryptoExpert));
                foreach (var definition in plan.Gifts) gifts.Add(new Gift { Definition = definition });
            }
            if (gifts.Count == 0) { complete = true; return; }
            var entry = EmporiumEntry.Instance ?? throw new InvalidOperationException("原版库存尚未就绪。");
            if (entry.invElement == null) throw new InvalidOperationException("原版主库存尚未就绪。");
            store.modData ??= new Dictionary<string, string>();
            void CheckOwner()
            {
                RequireOwner(store);
                if (interrupted) throw new InvalidOperationException("原生首次保存已介入，本次赠品交付结束。");
            }
            try
            {
                foreach (var gift in gifts)
                {
                    if (gift.Delivered) continue;
                    var id = gift.Definition.Identifier;
                    if (gift.Cleanup != null) throw new InvalidOperationException("此赠品已有交付尝试，不能再次创建：" + id);
                    var candidate = gift.Cleanup = new WorkroomItemCodec.Candidate(new NativeItemCodec.Candidate(store));
                    var item = gift.Item = gift.Definition.Native ? DirectoryMaster.Item(id, true) : ItemSetup.CreateNew(id);
                    if (item == null) throw new InvalidOperationException("找不到开局赠品：" + id);
                    candidate.Root = item;
                    looseGift = candidate;
                    CheckOwner();
                    candidate.Nodes = CollectNodes(item);
                    if (gift.Definition.Native) item.unitCount = 1;
                    if (item.identifier != id || item.unitCount != 1) throw new InvalidOperationException("开局赠品型号或数量不符：" + id);
                    if (id is ProductionCycleMachine.MillId or "satchel") Assemble(item, candidate, CheckOwner);
                    var placed = StartingGiftClaims.TryPlace(item, entry, CheckOwner);
                    if (placed) looseGift = null;
                    SetOwned(item, CheckOwner);
                    if (placed)
                    {
                        if (!StartingGiftClaims.InShop(item, entry))
                            throw new InvalidOperationException("设置所有权后开局赠品已离开交付位置：" + id);
                        if (plan.UnlockAssembler && id == NpcItemDefinitions.ContactCardId) store.modData[AssemblerClients.UnlockKey] = "1";
                    }
                    else
                    {
                        if (Attached(item)) throw new InvalidOperationException("开局赠品已进入其他位置，保留原物。");
                        var snapshot = WorkroomItemCodec.Capture(item);
                        CheckOwner();
                        looseGift = null; // Destroy owns its failure and cleanup receipt from here.
                        WorkroomItemCodec.Destroy(candidate);
                        CheckOwner();
                        if (WorkroomStorage.AcceptsBoxItem(id))
                        {
                            overflow ??= new WorkroomStorageState.Document();
                            overflow.Items.Add(new WorkroomStorageState.Record { Item = snapshot });
                        }
                        else if (id == ProductionCycleMachine.MillId)
                        {
                            overflow ??= new WorkroomStorageState.Document();
                            if (!WorkroomStorageState.PlaceAll(overflow.Items, new[] { new WorkroomStorageState.Record { Item = snapshot } }))
                                StartingGiftClaims.Reserve(store, snapshot);
                        }
                        else StartingGiftClaims.Reserve(store, snapshot);
                    }
                    gift.Delivered = true;
                }
            }
            finally
            {
                // Earlier confirmed overflow also belongs in the initial save if a later handoff fails.
                if (!interrupted) PublishOverflow(store);
            }
            CheckOwner();
            store.modData[AwardKey] = "1";
            complete = true;
        }
        catch (Exception ex)
        {
            if (looseGift != null && ReferenceEquals(driver, WorkroomDriver.Current) &&
                ReferenceEquals(token, driver.SaveSession.SessionToken) && looseGift.SameOwner && !Attached(looseGift.Root))
            {
                // An external callback can move the child independently. Only the
                // detached candidate and children still in its custody can retire.
                var root = looseGift.Root;
                looseGift.Nodes.RemoveAll(node => !ReferenceEquals(node, root) && Attached(node) &&
                    !ReferenceEquals(node.parentInventory?.GetParentItem(), root));
                try { WorkroomItemCodec.Destroy(looseGift); }
                catch (Exception cleanup) { throw new AggregateException("开局赠品交付和游离物品清理均失败。", ex, cleanup); }
            }
            throw new InvalidOperationException("开局特性赠品交付未完成。", ex);
        }
        finally { executing = false; }
    }

    private static void SetOwned(GameItem item, Action checkOwner)
    {
        if (GeneralHelper.IsItemOwned(item)) return;
        try { GeneralHelper.SetItemOwned(item, true); }
        catch (Exception error)
        {
            checkOwner();
            if (!GeneralHelper.IsItemOwned(item)) throw;
            Core.Log?.Warning("开局赠品归属回调异常，原物已确认玩家所有：" + error.Message);
        }
        checkOwner();
        if (!GeneralHelper.IsItemOwned(item)) throw new InvalidOperationException("开局赠品实际归属未确认。");
    }

    private static void Assemble(GameItem root, WorkroomItemCodec.Candidate candidate, Action checkOwner)
    {
        // Keep custody of the loose child from creation, including failures before native attachment.
        ItemFeatureHelper.SetShabby(root);
        SetOwned(root, checkOwner);
        checkOwner();
        var mill = root.identifier == ProductionCycleMachine.MillId;
        var child = mill ? PreBuiltItemHelper.EnergyCredit(20) : DirectoryMaster.Item("flashlight", true);
        if (child == null) throw new InvalidOperationException("开局赠品的内装物创建失败。");
        candidate.Nodes.Add(child);
        checkOwner();
        if (child.identifier != (mill ? "energy_credit" : "flashlight") || child.unitCount != 1)
            throw new InvalidOperationException("开局赠品的子件工厂返回了其他物品或数量。");
        if (!mill) ItemFeatureHelper.SetShabby(child);
        SetOwned(child, checkOwner);
        GameInventory target;
        if (mill) target = MachineHelper.GetBatterySlot(root);
        else
        {
            var grids = GraphUtils.FindAllChildrenType<GameGridInventory>(root.contentWindow);
            if (grids.Count != 1) throw new InvalidOperationException("开局挎包缺少唯一原生内格。");
            target = grids[0];
        }
        if (target == null || !ReferenceEquals(target.GetParentItem(), root))
            throw new InvalidOperationException("开局赠品子槽不属于当前机身或挎包。");
        var marker = target.TryFindOneValidInventorySlot(child);
        if (marker == null || !ReferenceEquals(marker.inventory, target) || marker.targetItem != null ||
            marker.numTransfer != 1 || !marker.IsValid())
            throw new InvalidOperationException("原生子槽拒收开局赠品：" + child.identifier);
        try { marker.TryAcceptOnce(-1); }
        catch (Exception error)
        {
            checkOwner();
            if (!WorkroomStorage.Contains(target, child)) throw;
            Core.Log?.Warning("赠品子槽回调异常，实际已接收原物：" + error.Message);
        }
        checkOwner();
        // COMPAT_REV13_154: read the installed cell through the common REV13/REV16 tag API.
        if (!WorkroomStorage.Contains(target, child) || !GeneralHelper.IsItemOwned(child) ||
            mill && (!ReferenceEquals(MachineHelper.GetBatterySlot(root).childItem, child) ||
                child.GetTagReadonly(PowerHelper.POWER_SOURCE_ITEM_ENERGY).GetInt() != 20))
            throw new InvalidOperationException("开局赠品内装物或电量未确认。");
    }

    private void PublishOverflow(PlayerStore store)
    {
        if (overflow == null || overflow.Items.Count == 0) return;
        RequireOwner(store);
        var raw = StorageDocumentCodec.WriteDocument(overflow, WorkroomStorageState.ValidateFormal)
            .ToString(Newtonsoft.Json.Formatting.None);
        if (store.modData.TryGetValue(WorkroomStorageState.SaveKey, out var existing) && existing != raw)
            throw new InvalidOperationException("新档储物记录与开局赠品冲突，保留原记录。");
        store.modData[WorkroomStorageState.SaveKey] = raw;
    }

    internal void InterruptForInitialSave(PlayerStore store)
    {
        RequireOwner(store);
        interrupted = true;
        PublishOverflow(store);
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
        if (StartingGiftClaims.Waiting(store))
            OperationNotices.Feedback(() => OperationNotices.Show(LanguageText.Get("starting_gift.claim_waiting")));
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
                if (entry != null && StartingGiftClaims.InShop(item, entry) && GeneralHelper.IsItemOwned(item))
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
        slot = 0; complete = initialSavePending = interrupted = false;
    }
    internal void Release() => SessionLeaving();
}
