using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using PCExpansion.FormalR02;

namespace PCExpansion;

internal sealed class ServerOrderContext
{
    internal readonly PlayerStore Owner;
    internal readonly FormalStorage Writer;
    internal readonly string Run;
    internal readonly int Slot;
    internal readonly long Epoch;
    internal ServerOrderContext(PlayerStore owner, FormalStorage writer, long epoch)
    { Owner = owner; Writer = writer; Run = owner.runID; Slot = owner.saveSlotId; Epoch = epoch; }
}

// Only native/storage access lives here. NpcCommerce remains the unique
// owner of every physical stock candidate, including failed cleanup.
internal sealed class ServerOrderAdapter
{
    private readonly WorkroomDriver driver;
    internal ServerOrderAdapter(WorkroomDriver driver) { this.driver = driver; }
    internal bool Enabled => driver.Enabled;
    internal ServerOrderContext Context(PlayerStore owner)
    {
        if (!driver.Enabled || !ReferenceEquals(NativeGameAccess.ExistingStore, owner) ||
            !driver.Storage.SessionMatches(owner) || !driver.Storage.State.Ready)
            throw new InvalidOperationException("预订必须等待正式保管会话就绪。");
        return new ServerOrderContext(owner, driver.Storage.Writer, driver.Storage.State.Epoch);
    }
    internal bool IsCurrent(ServerOrderContext context) => ReferenceEquals(WorkroomDriver.Current, driver) &&
        ReferenceEquals(NativeGameAccess.ExistingStore, context.Owner) &&
        context.Owner.runID == context.Run && context.Owner.saveSlotId == context.Slot &&
        driver.Storage.State.Epoch == context.Epoch && ReferenceEquals(driver.Storage.Writer, context.Writer) &&
        driver.Storage.SessionMatches(context.Owner);
    internal void RequireCurrent(ServerOrderContext context)
    { if (!IsCurrent(context)) throw new InvalidOperationException("预订原会话已变化，保留原来访凭据。"); }
    internal int Day => StoreStation.GetDayCounter();
    internal bool ComponentUnlocked => driver.LuoxiStory.Unlocked;
    internal bool DirectedUnlocked(int day) => ComponentUnlocked && day >= ServerOrderCatalog.DirectedStartDay;
    internal bool ServerReady => driver.ServerRoom.OriginalContextReady;
    internal bool ServerEnabled => driver.ServerRoom.Current?.Enabled == true;
    internal int HighestTier => driver.ServerRoom.Current is { } current && current.Enabled ? ServerRoomState.HighestTier(current) : 0;
    internal bool CommandsAllowed => driver.ServerCommandsAllowed && driver.ServerRoom.AllowCommands &&
        driver.ServerRoom.Ready && driver.Storage.State.Ready && driver.Storage.State.PendingRecords.Count == 0;
    internal bool ValidateServer() => driver.ServerRoom.ValidateCurrent();
    internal void RequireUnlock()
    {
        if (ComponentUnlocked && !driver.LuoxiStory.ValidateRaw())
            throw new InvalidOperationException("洛夕解锁原文已变化，暂停预订操作。");
    }
    internal (bool Present, string? Raw) Read(ServerOrderContext context)
    {
        RequireCurrent(context);
        var map = context.Owner.modData;
        return map != null && map.TryGetValue(ServerOrderCodec.SaveKey, out var value) ? (true, value) : (false, null);
    }
    internal void Write(ServerOrderContext context, string value)
    {
        // Dictionary<string,string> with its native default comparer has no
        // callback/await/native stage between this write and Runtime publication.
        context.Owner.modData ??= new Dictionary<string, string>();
        context.Owner.modData[ServerOrderCodec.SaveKey] = value;
    }
    internal void Schedule(Func<bool> step) => BusinessWork.Schedule("server-orders", step, delayMs: 50, intervalMs: 50);
    internal void CancelScheduled() => BusinessWork.Cancel("server-orders");
    internal StoreClient CreateVisitor() => AssemblerClients.CreatePhoneAssembler();
    internal void PrepareDialogue(StoreClient client)
    { AssemblerClients.ApplyDeliveryBudget(client); AssemblerClients.PrepareDeliveryDialogue(client); }
    internal void Enqueue(PlayerStore store, StoreClient visitor)
    { (store.storeClientManager ?? throw new InvalidOperationException("原生访客队列尚未就绪。")).AddNextClient(visitor); }
    internal List<StoreClient>? Queue(PlayerStore store) => store.storeClientManager?.clientStack;
    internal StoreClient? Visitor(PlayerStore store) => store.currentClientInstance?.GetClientBlueprint();
    internal bool Arrived(PlayerStore store) => store.isClientArrived;
    internal bool StockPending => driver.NpcCommerce.Pending;
    internal NpcStockState Probe(string order, string visit) =>
        driver.NpcCommerce.Probe(item => item.IsTag(ServerOrdersRuntime.ItemOrderPrefix + order) &&
            item.IsTag(ServerOrdersRuntime.ItemVisitPrefix + visit));
    internal bool? CounterHasRoom(GameItem item)
    {
        var counter = EmporiumEntry.Instance?.frontInvinvElement;
        if (counter == null || counter.IsInsertLocked()) return null;
        return counter.TryFindOneValidInventorySlot(item, false) != null;
    }
    internal void Stock(PlayerStore store, StoreClient visitor, string order, string visit, string identifier,
        bool directed, Action<bool?> capacity)
    {
        var orderTag = ServerOrdersRuntime.ItemOrderPrefix + order;
        var visitTag = ServerOrdersRuntime.ItemVisitPrefix + visit;
        driver.NpcCommerce.Stock(store, visitor, ServerOrdersRuntime.StockTag, "DELIVERY_ORDER_" + order,
            () => new List<string> { identifier }, 1, 1, id => id == identifier,
            item =>
            {
                item.EnableTag(orderTag, false); item.EnableTag(visitTag, false);
                if (directed) item.EnableTag(ServerOrdersRuntime.BPricingStockTag, false);
                if (item.FindItemFeatureByCategory("retailMarkUp") == null) item.AddItemFeature(ItemFeatureList.RetailMarkUp());
            }, item => item.IsTag(orderTag) && item.IsTag(visitTag),
            inspectBeforeSubmit: item => capacity(CounterHasRoom(item)));
    }
    internal bool UnpurchasedVisible(GameItem original, string order, string visit)
    {
        var reference = original.ReferenceKey();
        return driver.NpcCommerce.Probe(item => item.ReferenceKey() == reference &&
            item.IsTag(ServerOrdersRuntime.ItemOrderPrefix + order) &&
            item.IsTag(ServerOrdersRuntime.ItemVisitPrefix + visit)) == NpcStockState.Present;
    }
    internal IReadOnlyList<GameItem> Owned(PlayerStore store) =>
        store.FindAllItem(true) ?? throw new InvalidOperationException("玩家物品暂不可读。");
    internal void ClearRetail(GameItem item)
    {
        item.RemoveFeatureByCategory("retailMarkUp"); item.RemoveItemFeatureByID("retailMarkUp");
        item.DisableTag(ServerOrdersRuntime.StockTag, false);
        if (item.IsTag(ServerOrdersRuntime.BPricingStockTag)) item.DisableTag(ServerOrdersRuntime.BPricingStockTag, false);
    }
    internal void Prioritize(PlayerStore store) => driver.JiangbaiStory.Prioritize(store);
    internal void Wake() => BusinessRuntime.Wake();
    internal void Report(string stage, Exception error)
    { Core.Log?.Warning("机房预订 " + stage + " 未完成，保留原状态：" + error); }

    // Run after CollectionBusiness's admission prefix. These scopes observe
    // the original native call; they neither calculate cash nor own its items.
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.BuyItem))]
    internal static class BuyItemPatch
    {
        [HarmonyPriority(Priority.Last)]
        private static void Prefix(PlayerStore __instance, bool __runOriginal, out ServerOrdersRuntime.NativePurchaseCall? __state)
        { __state = __runOriginal ? WorkroomDriver.Current?.ServerOrders.BeginPurchaseCall(__instance, false) : null; }
        private static void Postfix(bool __runOriginal, ServerOrdersRuntime.NativePurchaseCall? __state)
        { if (__state != null) __state.Returned = __runOriginal; }
        private static Exception? Finalizer(Exception? __exception, ServerOrdersRuntime.NativePurchaseCall? __state) =>
            FinishCall(__state, __exception);
    }

    [HarmonyPatch(typeof(NegociationUIManager), nameof(NegociationUIManager.OnWholesaleClick))]
    internal static class WholesalePatch
    {
        [HarmonyPriority(Priority.Last)]
        private static void Prefix(bool __runOriginal, out ServerOrdersRuntime.NativePurchaseCall? __state)
        {
            var store = NativeGameAccess.ExistingStore;
            __state = __runOriginal && store != null
                ? WorkroomDriver.Current?.ServerOrders.BeginPurchaseCall(store, true) : null;
        }
        private static void Postfix(bool __runOriginal, ServerOrdersRuntime.NativePurchaseCall? __state)
        { if (__state != null) __state.Returned = __runOriginal; }
        private static Exception? Finalizer(Exception? __exception, ServerOrdersRuntime.NativePurchaseCall? __state) =>
            FinishCall(__state, __exception);
    }
    private static Exception? FinishCall(ServerOrdersRuntime.NativePurchaseCall? call, Exception? failure)
    {
        if (call != null)
            try { call.Runtime.FinishPurchaseCall(call, failure); }
            catch (Exception error) { call.Runtime.Report("purchase-return", error); }
        return failure;
    }

    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.OnItemBought))]
    internal static class PurchasePatch
    {
        private static void Prefix(PlayerStore __instance, GameItem gameItem, bool __runOriginal)
        {
            var runtime = WorkroomDriver.Current?.ServerOrders;
            if (!__runOriginal || runtime == null || !runtime.Owns(__instance)) return;
            // Keep the original observation before this native method can set
            // Owned and then throw. Its outer scope supplies completion later.
            try { runtime.ObservePurchase(__instance, gameItem); }
            catch (Exception error) { runtime.Report("purchase-callback", error); }
        }
    }
}
