using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PCExpansion;

internal sealed partial class ServerOrdersRuntime
{
    private const string DeliveryTag = "PCREPAIR_SERVER_ORDER_DELIVERY";
    private const string VisitPrefix = "PCREPAIR_SERVER_ORDER_VISIT_";
    private const string VisitDayPrefix = "PCREPAIR_SERVER_ORDER_DAY_";
    private const string ClientOrderPrefix = "PCREPAIR_SERVER_ORDER_REQUEST_";
    internal const string ItemOrderPrefix = "PCREPAIR_SERVER_ORDER_ITEM_";
    internal const string ItemVisitPrefix = "PCREPAIR_SERVER_ORDER_SOURCE_";
    private const string AttemptPrefix = "PCREPAIR_SERVER_ORDER_ATTEMPT_";
    private const string NoRoomPrefix = "PCREPAIR_SERVER_ORDER_NO_ROOM_";
    private const string StockFailedPrefix = "PCREPAIR_SERVER_ORDER_STOCK_FAILED_";
    internal const string StockTag = "PCREPAIR_SERVER_ORDER_STOCK";
    internal const string BPricingStockTag = "PCREPAIR_SERVER_ORDER_B_PRICE";

    private sealed class QueueTicket
    {
        internal readonly ServerOrderContext Context;
        internal readonly object Manager;
        internal readonly int Day;
        internal StoreClient? Visitor;
        internal string Identity = "";
        internal bool Attempted, EnqueueFailed;
        internal QueueTicket(ServerOrderContext context, object manager, int day)
        { Context = context; Manager = manager; Day = day; }
    }
    internal sealed class NativePurchaseCall
    {
        internal readonly ServerOrdersRuntime Runtime;
        internal readonly ServerOrderContext Context;
        internal readonly NativePurchaseCall? Parent;
        internal readonly bool CashPrecedesCallback;
        internal bool Returned;
        internal bool Completed;
        internal NativePurchaseCall(ServerOrdersRuntime runtime, ServerOrderContext context, NativePurchaseCall? parent, bool cashPrecedesCallback)
        { Runtime = runtime; Context = context; Parent = parent; CashPrecedesCallback = cashPrecedesCallback; }
    }
    private NativePurchaseCall? purchaseCall;

    internal NativePurchaseCall? BeginPurchaseCall(PlayerStore store, bool cashPrecedesCallback)
    {
        if (!adapter.Enabled || !Owns(store) || ProductionSupplyVisitors.IsSupplier(adapter.Visitor(store))) return null;
        var call = new NativePurchaseCall(this, bound!, purchaseCall, cashPrecedesCallback);
        purchaseCall = call;
        return call;
    }
    internal void FinishPurchaseCall(NativePurchaseCall call, Exception? failure)
    {
        if (!ReferenceEquals(call.Runtime, this) || !ReferenceEquals(purchaseCall, call))
            throw new InvalidOperationException("原生购买调用顺序与原预订观察不一致。");
        // OnItemBought sets Owned before BuyItem deducts cash. Only the exact
        // outer original returning normally is a completion witness.
        // A later presentation postfix may throw after this method's normal
        // return witness. It does not undo native payment/ownership.
        call.Completed = call.Returned && adapter.IsCurrent(call.Context);
        purchaseCall = call.Parent;
        if (!call.Completed)
        {
            // A proven unpaid/unowned single buy needs no further observation.
            // Keep ambiguous early-Owned or already-paid facts only to prevent
            // a later inventory scan from inventing a completed purchase.
            foreach (var pair in purchases.ToArray())
            {
                var observation = pair.Value;
                if (ReferenceEquals(observation.Call, call) && !call.CashPrecedesCallback &&
                    adapter.IsCurrent(observation.Context) && observation.Item.ReferenceKey() == observation.Reference &&
                    observation.Item.uniqueId == observation.NativeId && !GeneralHelper.IsItemOwned(observation.Item) &&
                    adapter.UnpurchasedVisible(observation.Item, pair.Key, observation.Visit))
                    purchases.Remove(pair.Key);
            }
            return;
        }
        // Native desk multi-buy immediately starts the next purchase. Finish
        // this normal return now without using save as a recovery trigger.
        if (purchaseCall == null)
        {
            executing = true;
            try { RequireDocument(); ReconcileOwned(); }
            finally { executing = false; }
        }
        if (adapter.IsCurrent(call.Context)) WorldChanged(call.Context.Owner);
    }

    private sealed class PurchaseObservation
    {
        internal readonly ServerOrderContext Context;
        internal readonly GameItem Item;
        internal readonly UiReference Reference;
        internal readonly int NativeId;
        internal readonly string Visit;
        internal readonly NativePurchaseCall? Call;
        internal PurchaseObservation(ServerOrderContext context, GameItem item, string visit, NativePurchaseCall? call)
        { Context = context; Item = item; Reference = item.ReferenceKey(); NativeId = item.uniqueId; Visit = visit; Call = call; }
    }
    private QueueTicket? queueTicket;
    private readonly Dictionary<string, PurchaseObservation> purchases = new(StringComparer.Ordinal);
    internal static bool IsDelivery(StoreClient? client) => AssemblerClients.IsPhoneAssembler(client) && client!.IsTag(DeliveryTag);

    internal void OnShutterOpened(PlayerStore store)
    {
        if (!adapter.Enabled || !Owns(store)) return;
        openedContext = bound; openedDay = adapter.Day;
        // The real native postfix is already after daily queue construction.
        // Do not delay its initial priority behind a new scheduler tick.
        Observe();
    }
    internal void PrioritizeQueued(PlayerStore store)
    {
        if (!adapter.Enabled || !Owns(store)) return;
        var stack = adapter.Queue(store);
        if (stack == null) return;
        for (var index = 0; index < stack.Count; index++)
        {
            var visitor = stack[index];
            if (!IsDelivery(visitor)) continue;
            if (index != 0) { stack.RemoveAt(index); stack.Insert(0, visitor); }
            // The existing story implementation preserves Luoxi/Jiangbai order.
            adapter.Prioritize(store);
            return;
        }
    }
    private void PrepareVisitor(StoreClient visitor, int day, IReadOnlyList<string> ids)
    {
        var visit = Guid.NewGuid().ToString("N");
        visitor.AddTag(DeliveryTag); visitor.AddTag(VisitPrefix + visit);
        visitor.AddTag(VisitDayPrefix + day.ToString(CultureInfo.InvariantCulture));
        foreach (var id in ids) visitor.AddTag(ClientOrderPrefix + id);
        adapter.PrepareDialogue(visitor);
    }
    private void ConfirmQueued(StoreClient visitor)
    {
        if (!IsDelivery(visitor)) throw new InvalidOperationException("仅自动送货来访可绑定订单。");
        var visit = Visit(visitor);
        if (visit == "") throw new InvalidOperationException("洛夕来访缺少订货批次身份。");
        AssemblerClients.ApplyDeliveryBudget(visitor);
        Commit(ServerOrderRules.PrepareDispatch(document!, visit, VisitDay(visitor), Requests(visitor)));
    }
    private void Arrange()
    {
        if (queueTicket != null || document == null || !adapter.ServerEnabled || bound == null) return;
        var store = bound.Owner;
        var manager = store.storeClientManager;
        var stack = adapter.Queue(store);
        if (manager == null || stack == null) return;
        var existing = stack.FirstOrDefault(IsDelivery);
        if (existing != null) { ConfirmQueued(existing); PrioritizeQueued(store); return; }
        if (IsDelivery(adapter.Visitor(store)) || document.LastVisitDay == adapter.Day ||
            document.Orders.Any(order => order.VisitId != "")) return;
        var due = document.Orders.Where(order => order.AvailableModel && order.VisitId == "" && order.DueDay <= adapter.Day)
            .Select(order => order.Id).ToArray();
        if (due.Length == 0) return;
        var ticket = new QueueTicket(bound, manager, adapter.Day);
        queueTicket = ticket;
        try
        {
            // Pure visitor construction is not physical stock custody. Retain
            // its returned reference before dialogue/native preparation.
            ticket.Visitor = adapter.CreateVisitor();
            adapter.RequireCurrent(ticket.Context);
            PrepareVisitor(ticket.Visitor, ticket.Day, due);
            adapter.RequireCurrent(ticket.Context);
            ticket.Identity = QueueIdentity(ticket.Visitor);
            ticket.Attempted = true;
            adapter.Enqueue(store, ticket.Visitor);
        }
        catch
        {
            // No queue invocation means no native insertion could have happened.
            if (!ticket.Attempted && ReferenceEquals(queueTicket, ticket)) queueTicket = null;
            else if (ticket.Attempted) ticket.EnqueueFailed = true;
            throw;
        }
        adapter.RequireCurrent(ticket.Context);
        ResolveQueue();
    }
    private void ResolveQueue()
    {
        var ticket = queueTicket;
        if (ticket == null) return;
        if (!ReferenceEquals(ticket.Context, bound) || !adapter.IsCurrent(ticket.Context)) return;
        var store = ticket.Context.Owner;
        if (!ReferenceEquals(store.storeClientManager, ticket.Manager) || adapter.Day < ticket.Day ||
            ticket.Visitor == null || !ticket.Attempted) return;
        var stack = adapter.Queue(store);
        if (stack == null) return;
        var visitor = adapter.Visitor(store);
        var found = ReferenceEquals(visitor, ticket.Visitor) || stack.Any(item => ReferenceEquals(item, ticket.Visitor));
        // An absent queue entry alone is not proof of failure: native GetNextClient
        // removes it before assigning currentClientInstance. Keep the original.
        if (!found)
        {
            // An unsuccessful enqueue gets one day to surface in the queue or current visitor.
            if (ticket.EnqueueFailed && adapter.Day > ticket.Day) queueTicket = null;
            return;
        }
        if (QueueIdentity(ticket.Visitor) != ticket.Identity)
            throw new InvalidOperationException("送货原访客批次、日期或订单已变化。");
        ConfirmQueued(ticket.Visitor);
        PrioritizeQueued(store);
        queueTicket = null;
    }

    internal void Stock(PlayerStore store, StoreClient visitor)
    {
        if (!adapter.Enabled || executing || purchaseCall != null || !Owns(store) || document == null || error != null ||
            !adapter.Arrived(store) || !IsDelivery(visitor) || !adapter.ServerEnabled) return;
        executing = true;
        try
        {
            RequireDocument();
            if (!ReferenceEquals(adapter.Visitor(store), visitor)) return;
            StockCore(visitor);
        }
        finally { executing = false; }
    }
    private void StockCore(StoreClient visitor)
    {
        var context = bound!;
        var visit = Visit(visitor);
        ConfirmQueued(visitor);
        Commit(ServerOrderRules.PrepareMarkArrived(document!, visit, Requests(visitor)));
        ReconcileOwned();
        var expected = Requests(visitor).ToHashSet(StringComparer.Ordinal);
        foreach (var original in document!.Orders.Where(order => order.VisitId == visit).ToArray())
        {
            adapter.RequireCurrent(context);
            var order = document!.Orders.SingleOrDefault(item => item.Id == original.Id);
            if (order == null || order.Placed || !order.AvailableModel) continue;
            if (!expected.Contains(order.Id)) throw new InvalidOperationException("来访货单与预订快照不一致。");
            var offered = adapter.Probe(order.Id, visit);
            if (offered == NpcStockState.Present)
            { Commit(ServerOrderRules.PrepareMarkPlaced(document, order.Id, visit)); continue; }
            if (offered == NpcStockState.Unknown)
                throw new InvalidOperationException("预订货物库存暂不可确认。");
            if (visitor.IsTag(AttemptPrefix + order.Id)) continue;
            visitor.AddTag(AttemptPrefix + order.Id);
            bool? room = null;
            try
            {
                adapter.Stock(context.Owner, visitor, order.Id, visit,
                    order.Identifier, order.Directed, value => room = value);
                adapter.RequireCurrent(context);
                if (adapter.Probe(order.Id, visit) != NpcStockState.Present)
                    throw new InvalidOperationException("预订货物上柜结果尚未确认。");
                Commit(ServerOrderRules.PrepareMarkPlaced(document!, order.Id, visit));
            }
            catch (Exception failure)
            {
                // A proven full counter is an ordinary result, with the same
                // per-visit attempt tag. Later free space never tops this up.
                if (adapter.IsCurrent(context) && room == false && !adapter.StockPending &&
                    adapter.Probe(order.Id, visit) == NpcStockState.Empty)
                    visitor.AddTag(NoRoomPrefix + order.Id);
                else
                {
                    visitor.AddTag(StockFailedPrefix + order.Id);
                    adapter.Report("stock", failure);
                }
            }
        }
    }
    internal ServerOrderDisplay.GreetingStatus Greeting(PlayerStore store, StoreClient visitor) =>
        DescribeGreeting(store, visitor, out _);

    private ServerOrderDisplay.GreetingStatus DescribeGreeting(PlayerStore store, StoreClient visitor, out List<ServerOrderRules.Order>? failedOrders)
    {
        failedOrders = null;
        if (!Owns(store) || document == null || error != null || !adapter.Arrived(store) || !IsDelivery(visitor))
            return ServerOrderDisplay.GreetingStatus.Failed;
        var visit = Visit(visitor);
        if (document!.LastVisitId != visit || !document.LastVisitArrived) return ServerOrderDisplay.GreetingStatus.Failed;
        var requests = Requests(visitor);
        if (requests.Count == 0) return ServerOrderDisplay.GreetingStatus.Failed;
        var full = !adapter.StockPending;
        var offered = false;
        foreach (var id in requests)
        {
            if (document.Purchased.Any(item => item.OrderId == id && item.VisitId == visit))
            { offered = true; continue; }
            var order = document.Orders.FirstOrDefault(item => item.Id == id && item.VisitId == visit);
            if (order == null) { full = false; continue; }
            if (order.Placed) { offered = true; continue; }
            if (visitor.IsTag(NoRoomPrefix + id)) continue;
            full = false;
            if (visitor.IsTag(StockFailedPrefix + id))
                (failedOrders ??= new List<ServerOrderRules.Order>()).Add(order);
        }
        if (offered) return ServerOrderDisplay.GreetingStatus.Offered;
        return full ? ServerOrderDisplay.GreetingStatus.CounterFull : ServerOrderDisplay.GreetingStatus.Failed;
    }

    internal void ObservePurchase(PlayerStore store, GameItem item)
    {
        if (!adapter.Enabled && purchaseCall == null || !Owns(store) || document == null || error != null || item == null) return;
        var order = document.Orders.SingleOrDefault(value => item.IsTag(ItemOrderPrefix + value.Id));
        if (order == null || order.VisitId == "") return;
        if (!item.IsTag(ItemVisitPrefix + order.VisitId) ||
            Core.Clean(item.identifier) != order.Identifier)
            throw new InvalidOperationException("成交观察与原预订型号或来访不一致。");
        if (!purchases.TryGetValue(order.Id, out var previous) || purchaseCall != null &&
            !ReferenceEquals(previous.Call, purchaseCall) && previous.Call?.Completed != true)
            purchases[order.Id] = new PurchaseObservation(bound!, item, order.VisitId, purchaseCall);
        // The outer call owns completion. A later event observes the same original
        // item; an interrupted native purchase is never replayed here.
        WorldChanged(store);
    }
    private void ReconcileOwned()
    {
        var context = bound!;
        if (document == null) return;
        foreach (var id in purchases.Keys.ToArray())
            if (document.Purchased.Any(item => item.OrderId == id)) purchases.Remove(id);
        var orders = document.Orders.Where(order => order.VisitId != "").ToArray();
        if (orders.Length == 0) return;
        adapter.RequireCurrent(context);
        IReadOnlyList<GameItem>? all = null;
        Dictionary<string, List<GameItem>>? byOrderTag = null;
        foreach (var order in orders)
        {
            purchases.TryGetValue(order.Id, out var observation);
            // The original method may have set Owned before failing or before
            // completing its parent cash/inventory operations. This fact is not
            // pending work; it only prevents interpreting the early flag as a sale.
            if (observation?.Call != null && !observation.Call.Completed)
            {
                // BuyItem calls OnItemBought before deducting cash; a failure
                // leaving the original unowned on the counter proves no sale.
                // Wholesale has already paid before its callback and cannot
                // use this evidence to cancel an interrupted observation.
                if (!observation.Call.CashPrecedesCallback && ReferenceEquals(observation.Context, context) &&
                    observation.Item.ReferenceKey() == observation.Reference &&
                    observation.Item.uniqueId == observation.NativeId &&
                    !GeneralHelper.IsItemOwned(observation.Item) &&
                    adapter.UnpurchasedVisible(observation.Item, order.Id, observation.Visit))
                    purchases.Remove(order.Id);
                continue;
            }
            var orderTag = ItemOrderPrefix + order.Id;
            if (all == null)
            {
                all = adapter.Owned(context.Owner);
                adapter.RequireCurrent(context);
            }
            IReadOnlyList<GameItem> candidates = all;
            if (orders.Length > 1)
            {
                if (byOrderTag == null)
                {
                    byOrderTag = orders.ToDictionary(row => ItemOrderPrefix + row.Id, _ => new List<GameItem>(), StringComparer.Ordinal);
                    foreach (var item in all)
                    {
                        if (item == null) throw new InvalidOperationException("玩家物品列表含无效项。");
                        foreach (var tag in item.modifiedState.dict.Keys)
                            if (byOrderTag.TryGetValue(tag, out var matches)) matches.Add(item);
                    }
                }
                candidates = byOrderTag[orderTag];
            }
            GameItem? owned = null;
            foreach (var item in candidates)
            {
                if (item == null) throw new InvalidOperationException("玩家物品列表含无效项。");
                if (!item.IsTag(orderTag) || !GeneralHelper.IsItemOwned(item)) continue;
                if (owned != null) throw new InvalidOperationException("同一预订出现多个已拥有实物。");
                if (!item.IsTag(ItemVisitPrefix + order.VisitId) ||
                    Core.Clean(item.identifier) != order.Identifier)
                    throw new InvalidOperationException("已拥有预订型号或来访凭据不一致。");
                owned = item;
            }
            if (owned == null)
            {
                if (purchases.TryGetValue(order.Id, out var observed) && observed.Call == null &&
                    adapter.IsCurrent(observed.Context) &&
                    observed.Item.ReferenceKey() == observed.Reference && observed.Item.uniqueId == observed.NativeId &&
                    !GeneralHelper.IsItemOwned(observed.Item) && adapter.UnpurchasedVisible(observed.Item, order.Id, observed.Visit))
                    purchases.Remove(order.Id);
                continue;
            }
            if (purchases.TryGetValue(order.Id, out var receipt) &&
                (!ReferenceEquals(receipt.Context, context) || owned.ReferenceKey() != receipt.Reference ||
                    owned.uniqueId != receipt.NativeId || receipt.Visit != order.VisitId))
                throw new InvalidOperationException("已拥有实物不属于原成交观察。");
            if (!order.Placed) Commit(ServerOrderRules.PrepareMarkPlaced(document!, order.Id, order.VisitId));
            adapter.ClearRetail(owned);
            // Native feature callbacks can move, insert or retag the other originals.
            all = null;
            byOrderTag = null;
            adapter.RequireCurrent(context);
            Commit(ServerOrderRules.PrepareCompletePurchased(document!, order.Id, order.VisitId));
            purchases.Remove(order.Id);
        }
    }
    private void ReleaseDeparted()
    {
        if (document == null || bound == null || document.LastVisitId == "" ||
            !document.Orders.Any(order => order.VisitId == document.LastVisitId) ||
            VisitorLive(bound.Owner, document.LastVisitId) || adapter.StockPending) return;
        var context = bound;
        var visit = document.LastVisitId;
        // A failed native purchase remains ambiguous until this exact visit and all its
        // sale stock have gone. Other purchase observations still own their normal checks.
        if (purchases.Values.Any(p => p.Visit != visit || p.Call?.Completed != false)) return;
        var day = adapter.Day;
        if (!document.LastVisitArrived && day <= document.LastVisitDay) return;
        foreach (var order in document.Orders.Where(order => order.VisitId == document.LastVisitId))
            if (adapter.Probe(order.Id, document.LastVisitId) != NpcStockState.Empty) return;
        adapter.RequireCurrent(context);
        Commit(ServerOrderRules.PrepareFinishVisit(document, visit, day));
        if (!ReferenceEquals(bound, context)) return;
        foreach (var id in purchases.Where(pair => pair.Value.Visit == visit).Select(pair => pair.Key).ToArray())
            purchases.Remove(id);
    }
    private bool VisitorLive(PlayerStore store, string visit)
    {
        var current = adapter.Visitor(store);
        if (IsDelivery(current) && Visit(current!) == visit) return true;
        var queue = adapter.Queue(store);
        return queue != null && queue.Any(item => IsDelivery(item) && Visit(item) == visit);
    }
    private static string QueueIdentity(StoreClient visitor) => Visit(visitor) + ":" +
        VisitDay(visitor).ToString(CultureInfo.InvariantCulture) + ":" + string.Join(",", Requests(visitor));
    private static string Visit(StoreClient visitor) => SingleGuid(visitor, VisitPrefix);
    private static int VisitDay(StoreClient visitor)
    {
        if (!int.TryParse(SingleValue(visitor, VisitDayPrefix), NumberStyles.None, CultureInfo.InvariantCulture, out var day) || day < 0)
            throw new InvalidOperationException("洛夕送货日期无效。");
        return day;
    }
    private static IReadOnlyList<string> Requests(StoreClient visitor)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (visitor.tag != null) foreach (var raw in visitor.tag)
        {
            var tag = Core.Clean(raw);
            if (!tag.StartsWith(ClientOrderPrefix, StringComparison.Ordinal)) continue;
            var id = tag.Substring(ClientOrderPrefix.Length);
            if (!ValidGuid(id) || !ids.Add(id)) throw new InvalidOperationException("洛夕订货身份无效或重复。");
        }
        if (ids.Count > ServerOrderRules.Limit) throw new InvalidOperationException("洛夕订货请求超过五笔。");
        return ids.OrderBy(id => id, StringComparer.Ordinal).ToArray();
    }
    private static string SingleGuid(StoreClient visitor, string prefix)
    {
        var found = SingleValue(visitor, prefix);
        if (found.Length != 0 && !ValidGuid(found)) throw new InvalidOperationException("洛夕来访身份无效。");
        return found;
    }
    private static string SingleValue(StoreClient visitor, string prefix)
    {
        string? result = null;
        if (visitor.tag != null) foreach (var raw in visitor.tag)
        {
            var tag = Core.Clean(raw);
            if (!tag.StartsWith(prefix, StringComparison.Ordinal)) continue;
            if (result != null) throw new InvalidOperationException("洛夕来访字段重复。");
            result = tag.Substring(prefix.Length);
        }
        return result ?? "";
    }
    private static bool ValidGuid(string id) => Guid.TryParseExact(id, "N", out var value) &&
        value != Guid.Empty && value.ToString("N") == id;
}
