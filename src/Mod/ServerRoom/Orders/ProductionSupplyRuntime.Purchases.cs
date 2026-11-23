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
        internal bool Returned;
        internal Exception? ObservationFailure;
        internal PurchaseCall(ProductionSupplyRuntime runtime, ServerOrderContext context, PurchaseCall? parent)
        { Runtime = runtime; Context = context; Parent = parent; }
    }
    internal sealed class Receipt
    {
        internal GameItem Item = null!;
        internal string Order = "", Visit = "";
        internal int NativeId, Count;
    }
    private PurchaseCall? purchaseCall;
    internal PurchaseCall? BeginPurchase(PlayerStore store)
    {
        if (!Ready || !ReferenceEquals(context!.Owner, store) || !ProductionSupplyVisitors.IsSupplier(Visitor)) return null;
        Require();
        return purchaseCall = new PurchaseCall(this, context, purchaseCall);
    }
    private static int OfferedCount(ProductionSupplyRules.Order order, GameItem item)
    {
        if (order.LooseStock) return item.identifier == order.ItemId ? item.unitCount : 0;
        return ProductionMaterialCrate.TryRead(item, out var id, out var count) &&
            id == order.ItemId && count == order.Quantity - order.Purchased ? count : 0;
    }
    internal void ObservePurchase(PlayerStore store, GameItem item)
    {
        var call = purchaseCall;
        if (call == null || !Current || !ReferenceEquals(context!.Owner, store)) return;
        try
        {
            if (!item.IsTag(StockTag)) return;
            var order = document!.Orders.SingleOrDefault(value => item.IsTag(OrderPrefix + value.Id) && item.IsTag(VisitPrefix + value.VisitId));
            var count = order == null ? 0 : OfferedCount(order, item);
            if (order == null || count < 1)
                throw new InvalidOperationException("供应成交与订单型号或数量不符。");
            var id = item.GetUniqueID();
            if (call.Receipts.Any(value => value.NativeId == id)) return;
            call.Receipts.Add(new Receipt { Item = item, Order = order.Id, Visit = order.VisitId, NativeId = id, Count = count });
        }
        catch (Exception failure)
        {
            // OnItemBought has already transferred ownership. BuyItem still owes
            // its native debit, and other wholesale lines may still be valid.
            if (call.ObservationFailure == null)
            {
                call.ObservationFailure = failure;
                Core.Log?.Warning("生产预约已跳过无法确认的成交记录：" + failure);
            }
        }
    }
    internal void FinishPurchase(PurchaseCall call)
    {
        if (!ReferenceEquals(purchaseCall, call)) throw new InvalidOperationException("供应购买调用顺序变化。");
        purchaseCall = call.Parent;
        if (!call.Returned || !ReferenceEquals(context, call.Context) || !Current) return;
        Require();
        // Wholesale charges the whole cart; per-item callback amounts can round differently.
        // Publish the quantities for the originals acquired by this call together.
        var next = document!;
        foreach (var receipt in call.Receipts)
        {
            if (receipt.Item.uniqueId != receipt.NativeId || !GeneralHelper.IsItemOwned(receipt.Item))
                throw new InvalidOperationException("供应成交原件没有归玩家所有。");
            next = ProductionSupplyRules.Purchase(next, receipt.Order, receipt.Visit, receipt.NativeId, receipt.Count);
        }
        if (!ReferenceEquals(next, document)) Commit(next);
        foreach (var receipt in call.Receipts) receipt.Item.DisableTag(StockTag, false);
        WorldChanged(call.Context.Owner);
    }
    internal void PurchaseFailed(Exception failure) => Fault(failure);
}
