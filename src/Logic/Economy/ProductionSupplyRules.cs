using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

// Published documents are replaced, never edited in place.
internal static class ProductionSupplyRules
{
    internal const int BasketOpeningDay = 55;
    internal const int BasketLeadDays = 2;
    internal const int MaximumPendingBaskets = 3;
    internal const int CurrentVersion = 3;

    internal sealed class Document
    {
        public int Version = CurrentVersion;
        public string Run = "";
        public int Slot;
        public long Revision;
        public int LastDieOrderDay = -4;
        public int MaterialLastOrderDay = -1, DieLastOrderDay = -1;
        public Dictionary<string, int> MaterialNextDay = new(StringComparer.Ordinal);
        public List<Order> Orders = new();
    }
    internal sealed class Order
    {
        public string Id = "", ItemId = "", VisitId = "", BasketId = "";
        public int Quantity, UnitPrice, OrderDay, DueDay, ArrivedDay = -1, Purchased;
        public bool CompanyOrder, LooseStock, Posted;
        public Dictionary<int, int> Receipts = new();
    }
    internal static Document New(string run, int slot) => new() { Run = run, Slot = slot };
    internal static Order? Active(Document value, ProductionSupplyChannel channel) =>
        value.Orders.SingleOrDefault(order => order.BasketId.Length == 0 && ProductionCatalog.Supply(order.ItemId).Channel == channel);

    private static int LegacyBasketMaximum(ProductionSupply supply) =>
        supply.ItemId == ProductionCatalog.UnliddedCpu(5) ? 2 : supply.MaximumQuantity;

    internal static int BasketMaximum(ProductionSupply supply) => (LegacyBasketMaximum(supply) + 1) / 2;

    internal static IEnumerable<Order> ForCompany(Document value, ProductionSupplyChannel channel) =>
        value.Orders.Where(order => ProductionCatalog.Supply(order.ItemId).Channel == channel);

    internal static bool LegacySupply(ProductionSupply supply) => supply.ItemId != "scrap_metal";

    private static int LastCompanyOrderDay(Document value, ProductionSupplyChannel channel) =>
        channel == ProductionSupplyChannel.Materials ? value.MaterialLastOrderDay : value.DieLastOrderDay;

    internal static int NextBasketDay(Document value, ProductionSupplyChannel channel) =>
        Math.Max(BasketOpeningDay, checked(LastCompanyOrderDay(value, channel) + 1));

    internal static string CanPlaceBasket(Document value, ProductionSupplyChannel channel, IReadOnlyDictionary<string, int> quantities, int day)
    {
        if (quantities.Count == 0) return "quantity";
        foreach (var pair in quantities)
        {
            var supply = ProductionCatalog.Supplies.FirstOrDefault(item => item.ItemId == pair.Key);
            if (supply == null || supply.Channel != channel || pair.Value < 1 || pair.Value > BasketMaximum(supply)) return "quantity";
        }
        if (day < NextBasketDay(value, channel)) return "cooldown";
        var pending = ForCompany(value, channel).Where(order => order.BasketId.Length != 0).Select(order => order.BasketId).Distinct().Count();
        return pending >= MaximumPendingBaskets ? "pending" : "";
    }

    internal static Document PlaceBasket(Document value, ProductionSupplyChannel channel, IReadOnlyDictionary<string, int> quantities, int day, string basketId)
    {
        if (!Guid.TryParseExact(basketId, "N", out _) || CanPlaceBasket(value, channel, quantities, day).Length != 0 ||
            value.Orders.Any(order => order.BasketId == basketId))
            throw new InvalidOperationException("公司订单不符合当前预约条件。");
        var next = Copy(value);
        if (channel == ProductionSupplyChannel.Materials) next.MaterialLastOrderDay = day;
        else next.DieLastOrderDay = day;
        foreach (var supply in ProductionCatalog.Supplies)
            if (quantities.TryGetValue(supply.ItemId, out var quantity))
                next.Orders.Add(CreateOrder(supply, quantity, day, BasketLeadDays, Guid.NewGuid().ToString("N"), basketId));
        return Finish(next);
    }

    internal static int AvailableDay(Document value, ProductionSupply supply)
    {
        var next = supply.Channel == ProductionSupplyChannel.Dies ? value.LastDieOrderDay + 4 :
            value.MaterialNextDay.TryGetValue(supply.ItemId, out var materialDay) ? materialDay : 0;
        return Math.Max(ProductionCatalog.AccessDay(supply.OpeningDay), next);
    }
    internal static string CanOrder(Document value, string itemId, int quantity, int day)
    {
        var supply = ProductionCatalog.Supplies.FirstOrDefault(item => item.ItemId == itemId);
        if (supply == null || !LegacySupply(supply) || quantity < 1 || quantity > supply.MaximumQuantity) return "quantity";
        if (day >= BasketOpeningDay || day < AvailableDay(value, supply)) return "cooldown";
        return Active(value, supply.Channel) != null ? "pending" : "";
    }
    internal static Document Place(Document value, string itemId, int quantity, int day, string id)
    {
        if (CanOrder(value, itemId, quantity, day).Length != 0) throw new InvalidOperationException("供应订单不符合当前预约条件。");
        var supply = ProductionCatalog.Supply(itemId);
        var next = Copy(value);
        next.Orders.Add(CreateOrder(supply, quantity, day, ProductionCatalog.AccessDay(2), id, ""));
        if (supply.Channel == ProductionSupplyChannel.Dies) next.LastDieOrderDay = day;
        return Finish(next);
    }

    private static Order CreateOrder(ProductionSupply supply, int quantity, int day, int lead, string id, string basketId) => new()
    {
        Id = id, BasketId = basketId, ItemId = supply.ItemId, Quantity = quantity, UnitPrice = checked((int)supply.UnitPrice),
        OrderDay = day, DueDay = checked(day + lead), CompanyOrder = basketId.Length != 0
    };
    internal static Document Dispatch(Document value, string id, string visit)
    {
        var next = Copy(value); var order = Find(next, id);
        if (order.VisitId.Length > 0 && order.VisitId != visit) throw new InvalidOperationException("供应订单已绑定另一来访。");
        order.VisitId = visit; return Finish(next);
    }
    internal static Document Arrive(Document value, string id, string visit, int day)
    {
        var next = Copy(value); var order = Find(next, id);
        if (order.VisitId != visit || day < order.DueDay) throw new InvalidOperationException("供应来访与交期不符。");
        if (order.ArrivedDay >= 0) return value;
        order.ArrivedDay = day;
        var supply = ProductionCatalog.Supply(order.ItemId);
        if (order.BasketId.Length == 0 && supply.Channel == ProductionSupplyChannel.Materials)
            next.MaterialNextDay[order.ItemId] = checked(day + supply.ReorderDays);
        return Finish(next);
    }
    internal static Document MarkPosted(Document value, string id)
    { var next = Copy(value); Find(next, id).Posted = true; return Finish(next); }
    internal static Document Purchase(Document value, string id, string visit, int nativeId, int quantity)
    {
        var next = Copy(value); var order = Find(next, id);
        if (order.VisitId != visit || order.ArrivedDay < 0 || quantity < 1) throw new InvalidOperationException("供应成交凭据无效。");
        if (order.Receipts.TryGetValue(nativeId, out var previous))
        { if (previous != quantity) throw new InvalidOperationException("同一供应成交数量变化。"); return value; }
        if (!order.LooseStock && quantity != order.Quantity - order.Purchased)
            throw new InvalidOperationException("供应封箱须按整箱成交。");
        if (order.Purchased + quantity > order.Quantity) throw new InvalidOperationException("供应成交超出原订单数量。");
        order.Receipts.Add(nativeId, quantity); order.Purchased += quantity; return Finish(next);
    }
    internal static Document Redispatch(Document value, string id)
    {
        var next = Copy(value); var order = Find(next, id);
        if (order.Purchased >= order.Quantity || order.BasketId.Length == 0 && order.Posted)
            throw new InvalidOperationException("供应货单已完成或不能重新派送。");
        order.VisitId = "";
        order.ArrivedDay = -1;
        order.Posted = false;
        order.LooseStock = false;
        return Finish(next);
    }
    internal static Document Depart(Document value, string id)
    {
        var next = Copy(value); var order = Find(next, id);
        if (order.ArrivedDay < 0) throw new InvalidOperationException("未到访订单不可清除。");
        next.Orders.Remove(order); return Finish(next);
    }
    private static Order Find(Document value, string id) => value.Orders.Single(order => order.Id == id);
    private static Document Finish(Document value) { value.Revision = checked(value.Revision + 1); Validate(value); return value; }
    private static Document Copy(Document value) => new()
    {
        Version = value.Version, Run = value.Run, Slot = value.Slot, Revision = value.Revision,
        LastDieOrderDay = value.LastDieOrderDay, MaterialLastOrderDay = value.MaterialLastOrderDay, DieLastOrderDay = value.DieLastOrderDay,
        MaterialNextDay = new(value.MaterialNextDay, StringComparer.Ordinal),
        Orders = value.Orders.Select(order => new Order { Id = order.Id, ItemId = order.ItemId, VisitId = order.VisitId, BasketId = order.BasketId,
            Quantity = order.Quantity, UnitPrice = order.UnitPrice, OrderDay = order.OrderDay, DueDay = order.DueDay,
            ArrivedDay = order.ArrivedDay, Purchased = order.Purchased, CompanyOrder = order.CompanyOrder,
            LooseStock = order.LooseStock, Posted = order.Posted, Receipts = new(order.Receipts) }).ToList()
    };
    internal static void Validate(Document value)
    {
        if (value.Version != CurrentVersion || string.IsNullOrWhiteSpace(value.Run) || value.Slot < 0 || value.Revision < 0 ||
            value.Orders == null || value.Orders.Count > 2 + MaximumPendingBaskets * ProductionCatalog.Supplies.Count ||
            value.MaterialNextDay == null || value.LastDieOrderDay < -4 ||
            !ValidCompanyOrderDay(value.MaterialLastOrderDay) || !ValidCompanyOrderDay(value.DieLastOrderDay))
            throw new InvalidOperationException("供应存档封套无效。");
        var channels = new HashSet<ProductionSupplyChannel>(); var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in value.MaterialNextDay)
            if (!ProductionCatalog.Supplies.Any(item => item.ItemId == pair.Key && LegacySupply(item) &&
                item.Channel == ProductionSupplyChannel.Materials) || pair.Value < 0)
                throw new InvalidOperationException("材料预约日期无效。");
        foreach (var order in value.Orders)
        {
            var supply = ProductionCatalog.Supplies.FirstOrDefault(item => item.ItemId == order.ItemId);
            var legacy = order.BasketId.Length == 0;
            if (supply == null || !Guid.TryParseExact(order.Id, "N", out _) || !ids.Add(order.Id) ||
                order.Quantity < 1 || order.UnitPrice <= 0 || order.OrderDay > int.MaxValue - BasketLeadDays ||
                (legacy
                    ? order.CompanyOrder || !LegacySupply(supply) || !channels.Add(supply.Channel) || order.Quantity > supply.MaximumQuantity ||
                      order.OrderDay < ProductionCatalog.AccessDay(supply.OpeningDay) ||
                      order.DueDay != order.OrderDay + 2 && order.DueDay != order.OrderDay + ProductionCatalog.AccessDay(2)
                    : !Guid.TryParseExact(order.BasketId, "N", out _) ||
                      order.Quantity > (order.CompanyOrder ? BasketMaximum(supply) : LegacyBasketMaximum(supply)) ||
                      order.OrderDay < BasketOpeningDay || order.OrderDay > LastCompanyOrderDay(value, supply.Channel) ||
                      order.DueDay != order.OrderDay + BasketLeadDays) ||
                order.ArrivedDay != -1 && order.ArrivedDay < order.DueDay ||
                order.VisitId.Length > 0 && !Guid.TryParseExact(order.VisitId, "N", out _) ||
                (order.ArrivedDay >= 0 || order.Posted) && order.VisitId.Length == 0 || order.Purchased < 0 || order.Purchased > order.Quantity ||
                supply.Channel == ProductionSupplyChannel.Materials && order.Purchased != 0 && order.Purchased != order.Quantity ||
                order.LooseStock && (order.CompanyOrder || supply.Channel != ProductionSupplyChannel.Dies || !order.Posted) ||
                order.CompanyOrder && order.Purchased != 0 && order.Purchased != order.Quantity ||
                order.Receipts == null || (order.CompanyOrder || supply.Channel == ProductionSupplyChannel.Materials) && order.Receipts.Count > 1 ||
                order.Receipts.Any(pair => pair.Key <= 0 || pair.Value < 1) || order.Receipts.Values.Sum() != order.Purchased)
                throw new InvalidOperationException("供应货单身份、数量、日期或成交记录无效。");
        }
        var baskets = value.Orders.Where(order => order.BasketId.Length != 0).GroupBy(order => order.BasketId);
        foreach (var basket in baskets)
        {
            var first = basket.First();
            if (basket.Any(order => order.OrderDay != first.OrderDay || order.CompanyOrder != first.CompanyOrder ||
                    first.CompanyOrder && ProductionCatalog.Supply(order.ItemId).Channel != ProductionCatalog.Supply(first.ItemId).Channel) ||
                basket.Select(order => order.ItemId).Distinct().Count() != basket.Count())
                throw new InvalidOperationException("供应订单批次日期或货单身份无效。");
        }
        foreach (var channel in new[] { ProductionSupplyChannel.Materials, ProductionSupplyChannel.Dies })
        {
            var batches = ForCompany(value, channel).Where(order => order.BasketId.Length != 0).GroupBy(order => order.BasketId).ToArray();
            if (batches.Length > MaximumPendingBaskets || batches.Select(batch => batch.First().OrderDay).Distinct().Count() != batches.Length)
                throw new InvalidOperationException("公司待结订单数量或日期无效。");
        }
    }

    private static bool ValidCompanyOrderDay(int day) => day == -1 || day >= BasketOpeningDay && day <= int.MaxValue - BasketLeadDays;
}
