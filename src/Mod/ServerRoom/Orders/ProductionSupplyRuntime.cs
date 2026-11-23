using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

internal sealed partial class ProductionSupplyRuntime
{
    internal const string StockTag = "PCREPAIR_PRODUCTION_SUPPLY_STOCK";
    internal const string OrderPrefix = "PCREPAIR_PRODUCTION_SUPPLY_ORDER_";
    internal const string VisitPrefix = "PCREPAIR_PRODUCTION_SUPPLY_VISIT_";
    private readonly WorkroomDriver driver;
    private ServerOrderContext? context;
    private ProductionSupplyRules.Document? document;
    private string? raw;
    private readonly HashSet<StoreClient> configuredVisitors = new();
    private string waitingForCounter = "";
    private bool executing;
    private int openedDay = -1;
    internal string Error { get; private set; } = "";
    internal ProductionSupplyRuntime(WorkroomDriver driver) { this.driver = driver; }
    internal bool Pending => executing || purchaseCall != null;
    internal bool Ready => Current && document != null && Error.Length == 0;
    internal ProductionSupplyRules.Document? CurrentOrders => Ready ? document : null;
    private bool Current => context != null && ReferenceEquals(WorkroomDriver.Current, driver) && driver.Enabled &&
        ReferenceEquals(NativeGameAccess.ExistingStore, context.Owner) && context.Owner.runID == context.Run && context.Owner.saveSlotId == context.Slot &&
        driver.Storage.State.Epoch == context.Epoch && ReferenceEquals(driver.Storage.Writer, context.Writer) && driver.Storage.SessionMatches(context.Owner);
    internal int Today => StoreStation.GetDayCounter();
    internal void SessionReady(PlayerStore owner)
    {
        if (context != null) { if (!Current) throw new InvalidOperationException("原供应会话未退役。"); WorldChanged(owner); return; }
        context = new ServerOrderContext(owner, driver.Storage.Writer, driver.Storage.State.Epoch);
        try
        {
            ProductionSupplyVisitors.EnsureRegistered();
            if (!Current) throw new InvalidOperationException("供应会话尚未就绪。");
            if (owner.modData != null && owner.modData.TryGetValue(ProductionSupplyCodec.SaveKey, out raw))
                document = ProductionSupplyCodec.Parse(raw, context.Run, context.Slot);
            else document = ProductionSupplyRules.New(context.Run, context.Slot);
            RestoreDialogues(); WorldChanged(owner);
        }
        catch (Exception failure) { Fault(failure); }
    }
    private void Require()
    {
        string? saved = null;
        if (!Ready || !driver.Storage.State.Ready) throw new InvalidOperationException("供应会话尚未就绪。");
        context!.Owner.modData?.TryGetValue(ProductionSupplyCodec.SaveKey, out saved);
        if (!string.Equals(saved, raw, StringComparison.Ordinal))
            throw new InvalidOperationException("供应订单原文或会话已变化。");
    }
    private void Commit(ProductionSupplyRules.Document next)
    {
        if (!Current) throw new InvalidOperationException("供应订单会话已变化。");
        var encoded = ProductionSupplyCodec.Serialize(next);
        context!.Owner.modData ??= new Dictionary<string, string>();
        context.Owner.modData[ProductionSupplyCodec.SaveKey] = encoded;
        raw = encoded; document = next;
    }
    internal bool Place(string itemId, int count, long revision, out string reason)
    {
        reason = "unavailable";
        if (!Ready || Pending || document!.Revision != revision || !WorkroomNativeContext.InventoryTransferAllowed()) return false;
        Require();
        var day = Today;
        reason = ProductionSupplyRules.CanOrder(document, itemId, count, day);
        if (reason.Length > 0) return false;
        Commit(ProductionSupplyRules.Place(document, itemId, count, day, Guid.NewGuid().ToString("N")));
        return true;
    }

    internal bool PlaceBasket(ProductionSupplyChannel channel, IReadOnlyDictionary<string, int> quantities, long revision, out string reason)
    {
        reason = "unavailable";
        if (!Ready || Pending || document!.Revision != revision || !WorkroomNativeContext.InventoryTransferAllowed()) return false;
        Require();
        var day = Today;
        reason = ProductionSupplyRules.CanPlaceBasket(document, channel, quantities, day);
        if (reason.Length > 0) return false;
        Commit(ProductionSupplyRules.PlaceBasket(document, channel, quantities, day, Guid.NewGuid().ToString("N")));
        return true;
    }

    internal bool IsKnown(string outputId) => driver.Production.IsKnown(outputId);
    internal bool PurchaseBlueprint(string outputId, out string reason)
    {
        reason = "unavailable";
        if (!Ready || Pending || !WorkroomNativeContext.InventoryTransferAllowed()) return false;
        Require();
        if (!ProductionCatalog.TryFind(outputId, out var recipe) || Today < recipe.BlueprintOpeningDay) return false;
        if (IsKnown(outputId)) { reason = "known"; return false; }
        var price = recipe.BlueprintPrice;
        if (context!.Owner.GetCash() < price) { reason = "cash"; return false; }
        // The production ledger owns preflight and the single cash/publication
        // operation. Its own storage lease prevents re-entry; marking this supplier
        // busy first would make that legitimate operation block itself.
        return driver.Production.TryLearn(outputId, checked((int)price), out reason);
    }
    internal void OnShutterOpened(PlayerStore store)
    { if (!Current || !ReferenceEquals(context!.Owner, store)) return; openedDay = Today; Observe(opening: true); }
    internal void WorldChanged(PlayerStore store)
    {
        if (!Current || !ReferenceEquals(context!.Owner, store)) return;
        var original = context;
        BusinessWork.Schedule("production-supplies", () =>
        { if (ReferenceEquals(original, context) && Current) Observe(); return false; }, delayMs: 50);
    }
    private StoreClient? Visitor => context?.Owner.currentClientInstance?.GetClientBlueprint();
    private List<StoreClient>? Queue => context?.Owner.storeClientManager?.clientStack;
    private static bool Matches(StoreClient client, ProductionSupplyRules.Order order) =>
        ProductionSupplyVisitors.IsSupplier(client) && client.IsTag(OrderPrefix + order.Id) && client.IsTag(VisitPrefix + order.VisitId);
    internal bool HasUnpostedStock(StoreClient visitor) =>
        Ready && context!.Owner.isClientArrived && ReferenceEquals(Visitor, visitor) &&
        document!.Orders.Any(order => !order.Posted && Matches(visitor, order));

    internal void CounterChanged(GameInventory inventory)
    {
        if (waitingForCounter.Length > 0 && ReferenceEquals(inventory, EmporiumEntry.Instance?.frontInvinvElement) &&
            Visitor?.IsTag(VisitPrefix + waitingForCounter) == true)
            WorldChanged(context!.Owner);
    }

    private bool Live(ProductionSupplyRules.Order order) =>
        (Visitor is { } visitor && Matches(visitor, order)) || Queue?.Any(client => Matches(client, order)) == true;
    private void Observe(bool opening = false)
    {
        if (!Ready || Pending || document!.Orders.Count == 0) return;
        executing = true;
        try
        {
            Require();
            RestoreDialogues();
            var store = context!.Owner;
            var visitor = Visitor;
            var arrived = visitor != null && store.isClientArrived;
            var refilled = false;
            var fullVisit = "";
            foreach (var order in document!.Orders.ToArray())
            {
                if (arrived && Matches(visitor!, order))
                {
                    if (order.ArrivedDay < 0) Commit(ProductionSupplyRules.Arrive(document, order.Id, order.VisitId, Today));
                    if (!order.Posted && !driver.NpcCommerce.Pending)
                    {
                        if (Stock(visitor!, document!.Orders.Single(item => item.Id == order.Id)))
                            refilled = true;
                        else fullVisit = order.VisitId;
                    }
                }
                else if (order.ArrivedDay >= 0 && !Live(order) && !driver.NpcCommerce.Pending &&
                    driver.NpcCommerce.Probe(item => item.IsTag(StockTag) && item.IsTag(OrderPrefix + order.Id)) == NpcStockState.Empty)
                {
                    if (order.Posted) Commit(ProductionSupplyRules.Depart(document, order.Id));
                    else if (order.ArrivedDay < Today) Commit(ProductionSupplyRules.Redispatch(document, order.Id));
                }
            }
            if (fullVisit.Length > 0 && fullVisit != waitingForCounter)
                driver.Storage.NotifyText(LanguageText.Get("production.supply.counter_full"));
            waitingForCounter = fullVisit;
            if (refilled && visitor!.isBusinessComplete)
            {
                // Native wholesale marks the visit complete after buying the
                // visible batch. A newly displayed batch is a real offer again.
                visitor!.isBusinessComplete = false;
                visitor.isOfferWholesale = true;
                NegociationUIManager.Instance.RefreshUI();
            }
            if (openedDay != Today || (!opening && store.storeState != PlayerStore.StoreState.OPEN) || Queue == null) return;
            var due = document!.Orders.Where(order => order.ArrivedDay < 0 && order.DueDay <= Today && !Live(order));
            var batches = due.GroupBy(order => (
                Basket: order.BasketId.Length > 0 ? order.BasketId : order.Id,
                Channel: ProductionCatalog.Supply(order.ItemId).Channel)).ToArray();
            if (batches.Length == 0) return;
            // AddNextClient inserts at index zero. Reverse the batches to keep
            // the oldest due orders and the existing material/die order first.
            for (var index = batches.Length - 1; index >= 0; index--) Arrange(batches[index].ToArray(), batches[index].Key.Channel);
            driver.JiangbaiStory.Prioritize(store);
        }
        catch (Exception failure) { Fault(failure); }
        finally { executing = false; }
    }
    private void Arrange(ProductionSupplyRules.Order[] orders, ProductionSupplyChannel channel)
    {
        var visit = orders.Select(order => order.VisitId).FirstOrDefault(id => id.Length > 0)
            ?? Guid.NewGuid().ToString("N");
        var visitor = ProductionSupplyVisitors.Create(channel);
        visitor.AddTag(VisitPrefix + visit);
        foreach (var order in orders)
        {
            visitor.AddTag(OrderPrefix + order.Id);
            if (order.VisitId.Length == 0) Commit(ProductionSupplyRules.Dispatch(document!, order.Id, visit));
        }
        BindDialogue(visitor, orders);
        context!.Owner.storeClientManager.AddNextClient(visitor);
        if (!Current) throw new InvalidOperationException("供应排队期间会话变化。");
    }
    private void RestoreDialogues()
    {
        if (document == null) return;
        var clients = new List<StoreClient>();
        if (Visitor != null) clients.Add(Visitor);
        if (Queue != null) clients.AddRange(Queue);
        configuredVisitors.RemoveWhere(client => !clients.Contains(client));
        foreach (var client in clients.Where(ProductionSupplyVisitors.IsSupplier))
        {
            if (client.isIntroduced || configuredVisitors.Contains(client)) continue;
            var orders = document.Orders.Where(value => Matches(client, value)).ToArray();
            if (orders.Length > 0) BindDialogue(client, orders);
        }
    }
    private void BindDialogue(StoreClient visitor, ProductionSupplyRules.Order[] orders)
    {
        ProductionSupplyVisitors.Configure(visitor, orders);
        configuredVisitors.Add(visitor);
    }
    private bool Stock(StoreClient visitor, ProductionSupplyRules.Order order)
    {
        try
        {
            var packed = !order.LooseStock;
            var stockId = packed ? ProductionMaterialCrate.Id : order.ItemId;
            driver.NpcCommerce.Stock(context!.Owner, visitor, StockTag, "PRODUCTION_SUPPLY_" + order.Id,
                () => new List<string> { stockId }, 1, 1, id => id == stockId,
                item => { if (packed) ProductionMaterialCrate.Pack(item, order);
                    else { item.SetUnitCount(order.Quantity - order.Purchased); item.SetValue(order.UnitPrice); }
                    item.GetUniqueID();
                    item.EnableTag(OrderPrefix + order.Id, false); item.EnableTag(VisitPrefix + order.VisitId, false); },
                item => item.IsTag(OrderPrefix + order.Id));
        }
        catch (InvalidOperationException failure) when (failure.InnerException is NpcStockFullException)
        {
            // The stock custodian cleaned its unplaced candidate. This row
            // can still be offered after a sale or a counter rearrangement.
            return false;
        }
        Require();
        Commit(ProductionSupplyRules.MarkPosted(document!, order.Id));
        return true;
    }
    private void Fault(Exception failure)
    { Error = failure.Message; Core.Log?.Warning("生产预约已停止本次操作：" + failure); }
    internal bool BeforeSave() => !Pending;
    internal bool BeforeSessionChange() => !Pending;
    internal void SessionLeaving() => Release();
    internal void Release()
    { BusinessWork.Cancel("production-supplies"); configuredVisitors.Clear(); waitingForCounter = ""; context = null; document = null; raw = null; Error = ""; openedDay = -1; purchaseCall = null; }
}
