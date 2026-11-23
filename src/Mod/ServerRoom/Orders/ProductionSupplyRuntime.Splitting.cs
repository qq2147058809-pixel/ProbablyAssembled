using System;
using System.Linq;

namespace PCExpansion;

internal sealed partial class ProductionSupplyRuntime
{
    internal sealed class SplitToken
    {
        internal readonly ProductionSupplyRuntime Runtime;
        internal readonly ServerOrderContext Context;
        internal readonly GameItem Source;
        internal readonly string Order, Visit, Item;
        internal readonly int UnitPrice, Count, OriginalCount, SourceId;
        internal SplitToken(ProductionSupplyRuntime runtime, ServerOrderContext context, GameItem source, ProductionSupplyRules.Order order, int count)
        { Runtime = runtime; Context = context; Source = source; Order = order.Id; Visit = order.VisitId; Item = order.ItemId;
            UnitPrice = order.UnitPrice; Count = count; OriginalCount = source.unitCount; SourceId = source.GetUniqueID(); }
    }
    internal SplitToken? BeginSplit(GameItem source, int count)
    {
        if (!source.IsTag(StockTag) || !ProductionCatalog.IsDieSupply(source.identifier) || GeneralHelper.IsItemOwned(source)) return null;
        Require();
        var order = document!.Orders.SingleOrDefault(value => source.IsTag(OrderPrefix + value.Id) && source.IsTag(VisitPrefix + value.VisitId));
        if (order?.LooseStock != true || source.identifier != order.ItemId || count < 1 || count >= source.unitCount)
            throw new InvalidOperationException("供应分堆不符合原订单数量或身份。");
        return new SplitToken(this, context!, source, order, count);
    }
    internal void FinishSplit(SplitToken token, GameItem result)
    {
        if (!Current || !ReferenceEquals(context, token.Context) || result == null || result.identifier != token.Item ||
            result.unitCount != token.Count || token.Source.uniqueId != token.SourceId || token.Source.unitCount != token.OriginalCount - token.Count)
            throw new InvalidOperationException("供应分堆回调改变了原订单或数量，本次转移已结束。");
        result.GetUniqueID();
        if (result.uniqueId == token.SourceId) throw new InvalidOperationException("供应分堆复用了原件身份。");
        // Native GetSplitItem creates a fresh directory item and carries none of
        // these facts. Only this supplier's unowned stock inherits its sale contract.
        // Establish vendor ownership before metadata writes can fail. A failed
        // handoff must not return an unpriced, player-owned split to the caller.
        GeneralHelper.SetItemOwned(result, false);
        result.EnableTag(OrderPrefix + token.Order, false);
        result.EnableTag(VisitPrefix + token.Visit, false);
        result.SetValue(token.UnitPrice);
        result.EnableTag(StockTag, false);
    }
}
