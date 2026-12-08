using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

internal sealed partial class ProductionSupplyRuntime
{
    internal sealed class PurchaseCall
    {
        internal readonly ProductionSupplyRuntime Runtime;
        internal readonly ServerOrderContext Context;
        internal readonly PurchaseCall? Parent;
        internal readonly List<Receipt> Receipts = new();
        internal readonly HashSet<int> ConflictingIds = new();
        internal readonly int CashBefore;
        internal long NestedDebit;
        internal readonly string WholesaleId;
        internal int? WholesaleQuote;
        internal bool Returned;
        internal string? Error;
        internal void Reject(int id, Receipt? prior, string reason)
        {
            ConflictingIds.Add(id);
            if (prior != null) Receipts.Remove(prior);
            if (Error != null) return;
            Error = reason;
            Core.Log?.Warning("生产预约已跳过无法确认的成交记录：" + reason);
        }
        internal PurchaseCall(ProductionSupplyRuntime runtime, ServerOrderContext context, PurchaseCall? parent, bool wholesale)
        {
            Runtime = runtime; Context = context; Parent = parent;
            CashBefore = context.Owner.GetCash();
            WholesaleId = wholesale ? Guid.NewGuid().ToString("N") : "";
        }
    }
    internal sealed class Receipt
    {
        internal GameItem Item = null!;
        internal string Order = "", Visit = "";
        internal int NativeId, Count, Cost;
    }
    private PurchaseCall? purchaseCall;
    internal PurchaseCall? BeginPurchase(PlayerStore store, bool wholesale)
    {
        if (!Ready || !ReferenceEquals(context!.Owner, store) || !ProductionSupplyVisitors.IsSupplier(Visitor)) return null;
        Require();
        return purchaseCall = new PurchaseCall(this, context, purchaseCall, wholesale);
    }
    internal void ObserveWholesaleQuote(PlayerStore store, int total)
    {
        if (purchaseCall is { } call && call.WholesaleId.Length != 0 && ReferenceEquals(call.Context.Owner, store))
            call.WholesaleQuote ??= total;
    }
    private static int OfferedCount(ProductionSupplyRules.Order order, GameItem item)
    {
        if (order.LooseStock) return item.identifier == order.ItemId ? item.unitCount : 0;
        return ProductionMaterialCrate.TryReadShipment(item, out var id, out var count) &&
            id == order.ItemId && count == order.Quantity - order.Purchased ? count : 0;
    }
    internal void ObservePurchase(PlayerStore store, GameItem item, int cost)
    {
        var call = purchaseCall;
        if (call == null || !Current || !ReferenceEquals(context!.Owner, store)) return;
        var id = item.uniqueId;
        if (call.ConflictingIds.Contains(id)) return;
        var priorReceipt = call.Receipts.FirstOrDefault(value => value.NativeId == id);
        ProductionSupplyRules.Order? order;
        int count;
        try
        {
            // Native ownership has changed, but BuyItem still owes its debit. An item
            // accessor patched by another mod can fail here, including on a repeat callback.
            if (!item.IsTag(StockTag)) return;
            id = item.GetUniqueID();
            var matches = document!.Orders.Where(value => item.IsTag(OrderPrefix + value.Id) &&
                item.IsTag(VisitPrefix + value.VisitId)).Take(2).ToArray();
            order = matches.Length == 1 ? matches[0] : null;
            count = order == null ? 0 : OfferedCount(order, item);
        }
        catch (Exception failure)
        {
            call.Reject(id, priorReceipt, failure.Message);
            return;
        }
        if (order == null || count < 1 || cost < 0)
        {
            call.Reject(id, priorReceipt, "供应成交与订单型号或数量不符。");
            return;
        }
        if (priorReceipt != null)
        {
            if (!ReferenceEquals(item, priorReceipt.Item) || priorReceipt.Cost != cost || priorReceipt.Count != count || priorReceipt.Order != order.Id || priorReceipt.Visit != order.VisitId)
                call.Reject(id, priorReceipt, "供应原件的重复成交回调不一致。");
            return;
        }
        call.Receipts.Add(new Receipt { Item = item, Order = order.Id, Visit = order.VisitId, NativeId = id, Count = count, Cost = cost });
    }
    internal void FinishPurchase(PurchaseCall call)
    {
        // A synchronous switch can already have released this stack and bound the next store.
        if (!ReferenceEquals(context, call.Context)) return;
        if (!ReferenceEquals(purchaseCall, call)) throw new InvalidOperationException("供应购买调用顺序变化。");
        purchaseCall = call.Parent;
        if (!Current) return;
        var change = (long)call.CashBefore - call.Context.Owner.GetCash();
        if (call.Parent != null) call.Parent.NestedDebit += change;
        if (!call.Returned || call.Receipts.Count == 0)
        {
            if (call.Error != null) Error = call.Error;
            return;
        }
        Require();
        var debit = checked((int)(change - call.NestedDebit));
        var wholesale = call.WholesaleId.Length > 0;
        // The wholesale body debits its one returned GetWholesalePrice before
        // reporting individually rounded costs, including non-order merchandise.
        var expected = wholesale ? call.WholesaleQuote : call.Receipts.Single().Cost;
        if (debit < 0 || expected != debit)
            throw new InvalidOperationException("供应成交现金变化与原生回调金额不符。");
        foreach (var receipt in call.Receipts)
            if (receipt.Item.uniqueId != receipt.NativeId || !GeneralHelper.IsItemOwned(receipt.Item))
                throw new InvalidOperationException("供应成交原件没有归玩家所有。");
        var next = ProductionSupplyRules.PurchaseBatch(document!, call.Receipts.Select(receipt =>
            (receipt.Order, receipt.Visit, receipt.NativeId, receipt.Count, receipt.Cost)), call.WholesaleId, wholesale ? debit : null);
        if (!ReferenceEquals(next, document)) Commit(next);
        foreach (var receipt in call.Receipts)
        {
            receipt.Item.DisableTag(StockTag, false);
            receipt.Item.DisableTag(OrderPrefix + receipt.Order, false);
            receipt.Item.DisableTag(VisitPrefix + receipt.Visit, false);
        }
        if (call.Error != null) Error = call.Error;
        else WorldChanged(call.Context.Owner);
    }
    internal void PurchaseFailed(Exception failure)
    {
        Error = failure.Message;
        Core.Log?.Warning("生产预约未核销本次异常成交：" + failure);
    }
}
