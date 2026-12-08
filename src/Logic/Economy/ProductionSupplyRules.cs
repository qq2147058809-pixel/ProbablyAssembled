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
    internal const int CurrentVersion = 4;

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
        public Dictionary<int, Payment> Receipts = new();
    }
    internal sealed class Payment
    {
        public int Quantity;
        public int? Cost; // Quantity-only receipts from versions 1–3 retain an unknown cost.
        public string WholesaleId = "";
        public int? WholesaleTotal; // Native cash debit for this transaction, shared across its rows.
    }
    internal static Document New(string run, int slot) => new() { Run = run, Slot = slot };
    internal static bool EarlyMix(Order order) => order.BasketId.Length != 0 && order.OrderDay < BasketOpeningDay;
    internal static bool CompanyBatch(Order order) => order.BasketId.Length != 0 && !EarlyMix(order);

    internal static Order? Active(Document value, ProductionSupplyChannel channel) =>
        ForCompany(value, channel).FirstOrDefault(order => !CompanyBatch(order));

    private static int LegacyBasketMaximum(ProductionSupply supply) =>
        supply.Cpu?.Tier == 5 ? 2 : supply.MaximumQuantity;

    internal static int BasketMaximum(ProductionSupply supply) => (LegacyBasketMaximum(supply) + 1) / 2;

    internal static int Remaining(ProductionSupply supply, IReadOnlyDictionary<string, int> selected, bool company)
    {
        var limit = company ? BasketMaximum(supply) : supply.MaximumQuantity;
        if (!ComponentCatalog.AmdEnabled || supply.Cpu is not { } cpu) return limit;
        var others = selected.Where(pair => pair.Key != supply.ItemId && ProductionCatalog.CpuForDie(pair.Key)?.Tier == cpu.Tier);
        return Math.Max(0, limit - others.Sum(pair => pair.Value));
    }

    internal static IEnumerable<Order> ForCompany(Document value, ProductionSupplyChannel channel) =>
        SavedCompanyOrders(value, channel).Where(order => ProductionCatalog.SupplyAvailable(order.ItemId));

    internal static IEnumerable<Order> SavedCompanyOrders(Document value, ProductionSupplyChannel channel) =>
        value.Orders.Where(order => ProductionCatalog.SavedSupplyLimits(order.ItemId)?.Channel == channel);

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
        if (quantities.Any(pair => pair.Value > Remaining(ProductionCatalog.Supply(pair.Key), quantities, true))) return "quantity";
        if (day < NextBasketDay(value, channel)) return "cooldown";
        var pending = SavedCompanyOrders(value, channel).Where(CompanyBatch).Select(order => order.BasketId).Distinct().Count();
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
        return SavedCompanyOrders(value, supply.Channel).Any(order => !CompanyBatch(order)) ? "pending" : "";
    }
    internal static string CanPlaceCpuOrder(Document value, IReadOnlyDictionary<string, int> quantities, int day)
    {
        if (!ComponentCatalog.AmdEnabled || quantities.Count == 0) return "quantity";
        var tier = ProductionCatalog.CpuForDie(quantities.First().Key)?.Tier;
        if (tier == null) return "quantity";
        foreach (var pair in quantities)
        {
            if (ProductionCatalog.CpuForDie(pair.Key)?.Tier != tier) return "quantity";
            var refusal = CanOrder(value, pair.Key, pair.Value, day);
            if (refusal.Length != 0) return refusal;
        }
        return quantities.Values.Sum() <= ProductionCatalog.Supply(quantities.First().Key).MaximumQuantity ? "" : "quantity";
    }

    internal static Document PlaceCpuOrder(Document value, IReadOnlyDictionary<string, int> quantities, int day, string group)
    {
        if (!Guid.TryParseExact(group, "N", out _) || value.Orders.Any(order => order.BasketId == group) ||
            CanPlaceCpuOrder(value, quantities, day).Length != 0) throw new InvalidOperationException("同档无盖 CPU 预约超出可订范围。");
        var next = Copy(value);
        foreach (var pair in quantities)
        {
            var order = CreateOrder(ProductionCatalog.Supply(pair.Key), pair.Value, day, ProductionCatalog.AccessDay(2),
                Guid.NewGuid().ToString("N"), group);
            order.CompanyOrder = false;
            next.Orders.Add(order);
        }
        next.LastDieOrderDay = day;
        return Finish(next);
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
    internal static Document Purchase(Document value, string id, string visit, int nativeId, int quantity, int cost) =>
        PurchaseBatch(value, new[] { (id, visit, nativeId, quantity, cost) }, "", null);

    internal static Document PurchaseBatch(Document value,
        IEnumerable<(string Order, string Visit, int NativeId, int Quantity, int Cost)> receipts, string transaction, int? total)
    {
        var next = value;
        foreach (var receipt in receipts)
        {
            var order = Find(next, receipt.Order);
            if (order.VisitId != receipt.Visit || order.ArrivedDay < 0 || receipt.Quantity < 1 || receipt.Cost < 0)
                throw new InvalidOperationException("供应成交凭据无效。");
            if (order.Receipts.TryGetValue(receipt.NativeId, out var previous))
            {
                if (previous.Quantity != receipt.Quantity || previous.Cost.HasValue && (previous.Cost != receipt.Cost ||
                    previous.WholesaleId != transaction || previous.WholesaleTotal != total))
                    throw new InvalidOperationException("同一原件的供应成交凭据变化。");
                continue;
            }
            if (!order.LooseStock && receipt.Quantity != order.Quantity - order.Purchased)
                throw new InvalidOperationException("供应封箱须按整箱成交。");
            if (receipt.Quantity > order.Quantity - order.Purchased) throw new InvalidOperationException("供应成交超出原订单数量。");
            if (ReferenceEquals(next, value))
            {
                next = Copy(value);
                order = Find(next, receipt.Order);
            }
            order.Receipts.Add(receipt.NativeId, new Payment { Quantity = receipt.Quantity, Cost = receipt.Cost,
                WholesaleId = transaction, WholesaleTotal = total });
            order.Purchased += receipt.Quantity;
            next.Revision = checked(next.Revision + 1);
        }
        if (!ReferenceEquals(next, value)) Validate(next);
        return next;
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
            value.Orders == null || value.Orders.Count > 2 + MaximumPendingBaskets * ProductionCatalog.SavedSupplyCount ||
            value.MaterialNextDay == null || value.LastDieOrderDay < -4 ||
            !ValidCompanyOrderDay(value.MaterialLastOrderDay) || !ValidCompanyOrderDay(value.DieLastOrderDay))
            throw new InvalidOperationException("供应存档封套无效。");
        var channels = new HashSet<ProductionSupplyChannel>(); var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in value.MaterialNextDay)
            if (!ProductionCatalog.Supplies.Any(item => item.ItemId == pair.Key && LegacySupply(item) &&
                item.Channel == ProductionSupplyChannel.Materials) || pair.Value < 0)
                throw new InvalidOperationException("材料预约日期无效。");
        var nativeIds = new HashSet<int>();
        var transactions = new Dictionary<string, (string Visit, int Total)>(StringComparer.Ordinal);
        foreach (var order in value.Orders)
        {
            var supply = ProductionCatalog.SavedSupplyLimits(order.ItemId);
            var mixed = EarlyMix(order);
            var legacy = order.BasketId.Length == 0 || mixed;
            if (supply == null || !Guid.TryParseExact(order.Id, "N", out _) || !ids.Add(order.Id) ||
                order.Quantity < 1 || order.UnitPrice <= 0 || order.OrderDay > int.MaxValue - BasketLeadDays ||
                (legacy
                    ? order.CompanyOrder || !LegacySupply(supply) || (!mixed && !channels.Add(supply.Channel)) ||
                      mixed && (supply.Cpu == null || !Guid.TryParseExact(order.BasketId, "N", out _) || order.OrderDay > value.LastDieOrderDay) || order.Quantity > supply.MaximumQuantity ||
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
                order.Receipts.Values.Sum(payment => (long)payment.Quantity) != order.Purchased)
                throw new InvalidOperationException("供应货单身份、数量、日期或成交记录无效。");
            foreach (var pair in order.Receipts)
            {
                var payment = pair.Value;
                if (pair.Key <= 0 || !nativeIds.Add(pair.Key) || payment.Quantity < 1 || payment.Cost < 0 ||
                    (payment.WholesaleId.Length == 0 ? payment.WholesaleTotal.HasValue : !payment.Cost.HasValue ||
                        !Guid.TryParseExact(payment.WholesaleId, "N", out _) || payment.WholesaleTotal is null or < 0))
                    throw new InvalidOperationException("供应成交原物或金额无效。");
                if (payment.WholesaleTotal is int total)
                {
                    var facts = (order.VisitId, total);
                    if (transactions.TryGetValue(payment.WholesaleId, out var prior) && prior != facts)
                        throw new InvalidOperationException("供应批发凭据的来访或实扣总额不一致。");
                    transactions[payment.WholesaleId] = facts;
                }
            }
        }
        var baskets = value.Orders.Where(order => order.BasketId.Length != 0).GroupBy(order => order.BasketId);
        foreach (var basket in baskets)
        {
            var first = basket.First();
            if (EarlyMix(first))
            {
                var supply = ProductionCatalog.SavedSupplyLimits(first.ItemId)!;
                if (!channels.Add(ProductionSupplyChannel.Dies) || supply.Cpu == null ||
                    basket.Any(row => ProductionCatalog.SavedSupplyLimits(row.ItemId)!.Cpu?.Tier != supply.Cpu.Tier) ||
                    basket.Sum(row => row.Quantity) > supply.MaximumQuantity)
                    throw new InvalidOperationException("无盖 CPU 预约的档位或合计数量无效。");
            }
            else if (first.CompanyOrder)
            {
                var cpuRows = basket.Where(row => ProductionCatalog.SavedSupplyLimits(row.ItemId)!.Cpu != null);
                if (cpuRows.GroupBy(row => ProductionCatalog.SavedSupplyLimits(row.ItemId)!.Cpu!.Tier)
                    .Any(tier => tier.Sum(row => row.Quantity) > BasketMaximum(ProductionCatalog.SavedSupplyLimits(tier.First().ItemId)!)))
                    throw new InvalidOperationException("公司 CPU 购物篮超过同档限额。");
            }
            if (basket.Any(order => order.OrderDay != first.OrderDay || order.CompanyOrder != first.CompanyOrder ||
                    first.CompanyOrder && ProductionCatalog.SavedSupplyLimits(order.ItemId)!.Channel != ProductionCatalog.SavedSupplyLimits(first.ItemId)!.Channel) ||
                basket.Select(order => order.ItemId).Distinct().Count() != basket.Count())
                throw new InvalidOperationException("供应订单批次日期或货单身份无效。");
        }
        foreach (var channel in new[] { ProductionSupplyChannel.Materials, ProductionSupplyChannel.Dies })
        {
            var batches = SavedCompanyOrders(value, channel).Where(CompanyBatch).GroupBy(order => order.BasketId).ToArray();
            if (batches.Length > MaximumPendingBaskets || batches.Select(batch => batch.First().OrderDay).Distinct().Count() != batches.Length)
                throw new InvalidOperationException("公司待结订单数量或日期无效。");
        }
    }

    private static bool ValidCompanyOrderDay(int day) => day == -1 || day >= BasketOpeningDay && day <= int.MaxValue - BasketLeadDays;
}
