using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

/// <summary>预订只保存采购意图；不持有实物、不扣款，不属于资产 Pending。</summary>
internal static class ServerOrderRules
{
    internal const int Version = 3, Limit = 5, OriginalLimit = 3;


    internal sealed class Document
    {
        public Document() { }
        public int Version { get; set; } = ServerOrderRules.Version;
        internal bool UpgradedFromV2 { get; set; }
        public string Run { get; set; } = "";
        public int Slot { get; set; }
        public long Revision { get; set; }
        public string LastVisitId { get; set; } = "";
        public int LastVisitDay { get; set; } = -1;
        public bool LastVisitArrived { get; set; }
        public List<string> DispatchedVisits { get; set; } = new();
        public List<Order> Orders { get; set; } = new();
        // Tombstones survive removal from Orders and prevent late native purchase replay.
        public List<Purchase> Purchased { get; set; } = new();
        public int CatalogDay { get; set; } = -1;
        public List<ServerOrderCatalog.Model> Catalog { get; set; } = new();
    }

    internal sealed class Order
    {
        public Order() { }
        public string Id { get; set; } = "";
        public string Kind { get; set; } = "";
        public int Tier { get; set; }
        public string ModelId { get; set; } = "";
        public string VisitId { get; set; } = "";
        public int DueDay { get; set; }
        internal string Identifier => ModelId.Length != 0 ? ModelId : ServerOrderCatalog.Identifier(Kind, Tier);
        internal bool AvailableModel => ServerOrderCatalog.WithdrawnVariant(ModelId) == null;
        public bool Placed { get; set; }
        public int OrderDay { get; set; } = -1;
        public bool Directed { get; set; }
    }

    internal sealed class Purchase
    {
        public Purchase() { }
        public string OrderId { get; set; } = "";
        public string VisitId { get; set; } = "";
        public string Kind { get; set; } = "";
        public int Tier { get; set; }
        public string ModelId { get; set; } = "";
        public int OrderDay { get; set; } = -1;
        public bool Directed { get; set; }
    }

    internal sealed class Change
    {
        internal Document Next { get; }
        internal bool Changed { get; }
        internal Change(Document next, bool changed = true) { Next = next; Changed = changed; }
    }

    internal static Document New(string run, int slot)
    {
        var value = new Document { Run = run, Slot = slot };
        Validate(value);
        return value;
    }

    // The source is the caller's validated immutable published value. Copy
    // only its order facts, never a JSON image or native binding.
    internal static Document Clone(Document value) => new()
    {
        Version = value.Version, Run = value.Run, Slot = value.Slot, Revision = value.Revision,
        LastVisitId = value.LastVisitId, LastVisitDay = value.LastVisitDay,
        LastVisitArrived = value.LastVisitArrived, DispatchedVisits = new List<string>(value.DispatchedVisits),
        Orders = value.Orders.Select(order => new Order { Id = order.Id, Kind = order.Kind, Tier = order.Tier, ModelId = order.ModelId,
            VisitId = order.VisitId, DueDay = order.DueDay, Placed = order.Placed, OrderDay = order.OrderDay, Directed = order.Directed }).ToList(),
        Purchased = value.Purchased.Select(purchase => new Purchase { OrderId = purchase.OrderId,
            VisitId = purchase.VisitId, Kind = purchase.Kind, Tier = purchase.Tier, ModelId = purchase.ModelId, OrderDay = purchase.OrderDay, Directed = purchase.Directed }).ToList(),
        CatalogDay = value.CatalogDay, Catalog = value.Catalog.Select(model =>
            new ServerOrderCatalog.Model { Kind = model.Kind, Tier = model.Tier, ModelId = model.ModelId }).ToList()
    };

    internal static Change PrepareRefreshCatalog(Document source, int today, IReadOnlyList<ServerOrderCatalog.Model> selection)
    {
        RequireDay(today);
        if (today < source.CatalogDay || today < source.LastVisitDay) throw new InvalidOperationException("配件目录日期倒退。");
        var sameDay = today == source.CatalogDay;
        if (sameDay && !source.Catalog.Any(model => model.Tier == 5)) return new Change(source, false);
        if (selection == null || selection.Any(model => model.Tier == 5))
            throw new InvalidOperationException("每日配件目录必须使用 T1–T4 型号。");
        // Keep the lower-tier rows of a legacy published catalog in their original order.
        // Only the vacated T5 positions are filled from today's deterministic draw.
        var models = sameDay ? source.Catalog.Where(model => model.Tier < 5).Concat(selection)
            .GroupBy(model => model.Key, StringComparer.Ordinal).Select(group => group.First())
            .Take(ServerOrderCatalog.DailyCount) : selection;
        var next = Advance(source); next.CatalogDay = today;
        next.Catalog = models.Select(model => new ServerOrderCatalog.Model { Kind = model.Kind, Tier = model.Tier, ModelId = model.ModelId }).ToList();
        return Checked(next);
    }

    private static string OfferedModel(Document source, string kind, int tier) =>
        source.Catalog.FirstOrDefault(row => row.Kind == kind && row.Tier == tier)?.ModelId ?? "";

    internal static bool Available(Document source, string kind, int tier, int today, string exceptOrder = "")
    {
        var directed = ServerOrderCatalog.IsDirected(kind, tier);
        var category = ServerOrderCatalog.Category(kind);
        var selected = directed ? ServerOrderCatalog.Variant(kind)?.Id ?? "" : OfferedModel(source, category, tier);
        if (ServerOrderCatalog.WithdrawnVariant(kind) != null || ServerOrderCatalog.WithdrawnVariant(selected) != null) return false;
        if (today < 0 || !directed && (source.CatalogDay != today ||
            !source.Catalog.Any(model => model.Kind == category && model.Tier == tier))) return false;
        return !source.Orders.Any(order => order.Id != exceptOrder && order.OrderDay == today &&
                order.Kind == category && order.Tier == tier && (!directed || order.ModelId == selected)) &&
            !source.Purchased.Any(purchase => purchase.OrderDay == today && purchase.Kind == category && purchase.Tier == tier && (!directed || purchase.ModelId == selected));
    }

    internal static Change PrepareAdd(Document source, string orderId, string kind, int tier, int today, int limit = OriginalLimit)
    {
        Model(kind, tier);
        RequireDay(today);
        if (today < source.LastVisitDay || today < source.CatalogDay) throw new InvalidOperationException("预订日期早于最新来访或配件目录。");
        if (!Id(orderId) || source.Orders.Any(order => order.Id == orderId) ||
            source.Purchased.Any(purchase => purchase.OrderId == orderId))
            throw new InvalidOperationException("预订身份无效或重复。");
        if (limit != OriginalLimit && limit != Limit || source.Orders.Count >= limit) throw new InvalidOperationException("未购买订单已达共享上限。");
        if (ServerOrderCatalog.IsComponent(kind) && !Available(source, kind, tier, today)) throw new InvalidOperationException("该配件今日不可预订。");
        var next = Advance(source);
        next.Orders.Add(new Order { Id = orderId, Kind = ServerOrderCatalog.Category(kind), Tier = tier, ModelId = ServerOrderCatalog.Variant(kind)?.Id ?? OfferedModel(source, kind, tier), DueDay = checked(today + 1),
            OrderDay = ServerOrderCatalog.IsComponent(kind) ? today : -1, Directed = ServerOrderCatalog.IsDirected(kind, tier) });
        return Checked(next);
    }

    internal static Change PrepareReplace(Document source, string orderId, string kind, int tier, int today = -1)
    {
        Model(kind, tier);
        var order = Find(source, orderId);
        Editable(order);
        if (today >= 0 && (today < source.LastVisitDay || today < source.CatalogDay)) throw new InvalidOperationException("修改订单日期倒退。");
        var category = ServerOrderCatalog.Category(kind);
        var modelId = ServerOrderCatalog.Variant(kind)?.Id ?? OfferedModel(source, kind, tier);
        if (order.Kind == category && order.Tier == tier && order.ModelId == modelId) return new Change(source, false);
        if (ServerOrderCatalog.IsComponent(kind) && !Available(source, kind, tier, today, orderId)) throw new InvalidOperationException("该配件今日不可预订。");
        var next = Advance(source); var replacement = Find(next, orderId);
        replacement.Kind = category; replacement.Tier = tier; replacement.ModelId = modelId;
        replacement.OrderDay = ServerOrderCatalog.IsComponent(kind) ? today : -1;
        replacement.Directed = ServerOrderCatalog.IsDirected(kind, tier);
        if (replacement.OrderDay >= 0) replacement.DueDay = checked(today + 1);
        return Checked(next);
    }

    internal static Change PrepareCancel(Document source, string orderId)
    {
        Editable(Find(source, orderId));
        var next = Advance(source); next.Orders.RemoveAll(order => order.Id == orderId);
        return Checked(next);
    }

    // Caller proves enqueue success with the exact persisted visitor snapshot.
    internal static Change PrepareDispatch(Document source, string visitId, int visitDay, IReadOnlyCollection<string> orderIds)
    {
        RequireVisit(visitId); RequireDay(visitDay);
        var intended = Snapshot(orderIds);
        if (source.LastVisitId == visitId)
        {
            if (source.LastVisitDay != visitDay) throw new InvalidOperationException("重试来访日期不一致。");
            if (source.Orders.Any(order => order.VisitId == visitId))
            {
                var frozen = source.Orders.Where(order => order.VisitId == visitId).Select(order => order.Id)
                    .Concat(source.Purchased.Where(purchase => purchase.VisitId == visitId).Select(purchase => purchase.OrderId));
                if (!intended.SetEquals(frozen)) throw new InvalidOperationException("重试来访订单快照不一致。");
            }
            return new Change(source, false);
        }
        if (source.DispatchedVisits.Contains(visitId, StringComparer.Ordinal))
            throw new InvalidOperationException("不能重放此前来访的订货批次。");
        if (visitDay <= source.LastVisitDay || source.Orders.Any(order => order.VisitId != ""))
            throw new InvalidOperationException("当天已派送或上一批来访尚未结束。");
        var due = source.Orders.Where(order => order.DueDay <= visitDay && order.VisitId == "" &&
                (order.AvailableModel || intended.Contains(order.Id)))
            .Select(order => order.Id).ToHashSet(StringComparer.Ordinal);
        if (intended.Count == 0 || !intended.SetEquals(due))
            throw new InvalidOperationException("订货批次须恰好包含全部到期未锁定订单。");
        var next = Advance(source);
        next.LastVisitId = visitId; next.LastVisitDay = visitDay;
        next.LastVisitArrived = false; next.DispatchedVisits.Add(visitId);
        foreach (var order in next.Orders.Where(order => intended.Contains(order.Id))) order.VisitId = visitId;
        return Checked(next);
    }

    internal static Change PrepareMarkArrived(Document source, string visitId, IReadOnlyCollection<string> orderIds)
    {
        RequireVisit(visitId);
        var intended = Snapshot(orderIds);
        if (source.LastVisitId != visitId) throw new InvalidOperationException("到店来访与预订快照不一致。");
        var expected = source.Orders.Where(order => order.VisitId == visitId).Select(order => order.Id)
            .Concat(source.Purchased.Where(purchase => purchase.VisitId == visitId).Select(purchase => purchase.OrderId))
            .ToHashSet(StringComparer.Ordinal);
        if (!expected.SetEquals(intended)) throw new InvalidOperationException("到店时冻结订单与原访客请求不一致。");
        if (source.LastVisitArrived) return new Change(source, false);
        if (!source.Orders.Any(order => order.VisitId == visitId))
            throw new InvalidOperationException("该来访的订单已结束。");
        var next = Advance(source); next.LastVisitArrived = true;
        return Checked(next);
    }

    internal static Change PrepareMarkPlaced(Document source, string orderId, string visitId)
    {
        RequireVisit(visitId);
        if (!Id(orderId)) throw new InvalidOperationException("预订身份无效。");
        var receipt = source.Purchased.SingleOrDefault(purchase => purchase.OrderId == orderId);
        if (receipt != null)
        {
            if (receipt.VisitId != visitId) throw new InvalidOperationException("上柜回调来访身份与成交凭据不一致。");
            return new Change(source, false);
        }
        var order = Find(source, orderId);
        if (order.VisitId != visitId || !source.LastVisitArrived)
            throw new InvalidOperationException("上柜订单未绑定当前已到店来访。");
        if (order.Placed) return new Change(source, false);
        var next = Advance(source); Find(next, orderId).Placed = true;
        return Checked(next);
    }

    // The caller proves departure or definitive disappearance. Unseen visitors
    // cannot cancel orders; items without a counter place are retried tomorrow.
    internal static Change PrepareFinishVisit(Document source, string visitId, int currentDay)
    {
        RequireVisit(visitId); RequireDay(currentDay);
        if (!source.DispatchedVisits.Contains(visitId, StringComparer.Ordinal))
            throw new InvalidOperationException("不能结束未登记的来访。");
        if (source.LastVisitId != visitId) return new Change(source, false);
        if (currentDay < source.LastVisitDay) throw new InvalidOperationException("离店日期早于派送日期。");
        if (!source.Orders.Any(order => order.VisitId == visitId)) return new Change(source, false);
        var next = Advance(source);
        if (source.LastVisitArrived) next.Orders.RemoveAll(order => order.VisitId == visitId && order.Placed && order.AvailableModel);
        foreach (var order in next.Orders.Where(order => order.VisitId == visitId))
        {
            order.VisitId = ""; order.Placed = false;
            if (order.AvailableModel) order.DueDay = Math.Max(order.DueDay, checked(currentDay + 1));
        }
        return Checked(next);
    }

    // This records external native ownership/payment proof; it never creates an item.
    internal static Change PrepareCompletePurchased(Document source, string orderId, string visitId)
    {
        RequireVisit(visitId);
        if (!Id(orderId)) throw new InvalidOperationException("预订身份无效。");
        var done = source.Purchased.SingleOrDefault(purchase => purchase.OrderId == orderId);
        if (done != null)
        {
            if (done.VisitId != visitId) throw new InvalidOperationException("成交回调来访身份与凭据不一致。");
            return new Change(source, false);
        }
        var order = Find(source, orderId);
        if (order.VisitId != visitId || !order.Placed || !source.LastVisitArrived)
            throw new InvalidOperationException("该订单未在成交回调的来访中上柜。");
        var next = Advance(source);
        next.Orders.RemoveAll(entry => entry.Id == orderId);
        next.Purchased.Add(new Purchase { OrderId = orderId, VisitId = visitId, Kind = order.Kind, Tier = order.Tier, ModelId = order.ModelId,
            OrderDay = order.OrderDay, Directed = order.Directed });
        return Checked(next);
    }

    internal static void Validate(Document value)
    {
        if (value == null || value.Version != Version || !Token(value.Run) || value.Slot < 0 || value.Revision < 0 ||
            value.LastVisitId == null || value.DispatchedVisits == null || value.Orders == null || value.Purchased == null ||
            value.Orders.Count > Limit || value.LastVisitDay < -1 || value.Catalog == null || value.CatalogDay < -1)
            throw new InvalidOperationException("预订封套字段无效。");
        var visits = new HashSet<string>(StringComparer.Ordinal);
        foreach (var visit in value.DispatchedVisits)
            if (!Token(visit) || !visits.Add(visit)) throw new InvalidOperationException("预订来访身份无效或重复。");
        if (value.DispatchedVisits.Count == 0 ? value.LastVisitId != "" || value.LastVisitArrived || value.LastVisitDay != -1 : value.LastVisitId != value.DispatchedVisits[^1] || value.LastVisitDay < 1)
            throw new InvalidOperationException("最新订货来访与历史不一致。");
        var identities = new HashSet<string>(StringComparer.Ordinal);
        var dailyModels = new HashSet<string>(StringComparer.Ordinal);
        if (value.CatalogDay == -1 ? value.Catalog.Count != 0 : value.Catalog.Count != ServerOrderCatalog.DailyCount)
            throw new InvalidOperationException("每日配件目录数量无效。");
        foreach (var model in value.Catalog)
            if (model == null || !ServerOrderCatalog.IsComponent(model.Kind) || model.Tier is < 1 or > 5 ||
                !ServerOrderCatalog.SavedMatches(model.Kind, model.Tier, model.ModelId) || !dailyModels.Add(model.Key))
                throw new InvalidOperationException("每日配件目录型号无效或重复。");
        var reservations = new HashSet<string>(StringComparer.Ordinal);
        foreach (var order in value.Orders)
        {
            if (order == null || !Id(order.Id) || !identities.Add(order.Id) || order.VisitId == null ||
                order.DueDay < 1 || order.VisitId != "" && (order.VisitId != value.LastVisitId || order.DueDay > value.LastVisitDay) ||
                order.Placed && (order.VisitId == "" || !value.LastVisitArrived))
                throw new InvalidOperationException("预订身份或冻结批次无效。");
            Model(order.Kind, order.Tier);
            Reservation(order.Kind, order.Tier, order.ModelId, order.OrderDay, order.DueDay, order.Directed, value, dailyModels, reservations);
        }
        var purchasedPerVisit = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var purchase in value.Purchased)
        {
            if (purchase == null || !Id(purchase.OrderId) || !identities.Add(purchase.OrderId) || !visits.Contains(purchase.VisitId))
                throw new InvalidOperationException("预订成交凭据无效或与未购买订单重复。");
            purchasedPerVisit.TryGetValue(purchase.VisitId, out var count);
            if (count >= Limit) throw new InvalidOperationException("同一来访的预订成交数量超出五笔。");
            Model(purchase.Kind, purchase.Tier);
            Reservation(purchase.Kind, purchase.Tier, purchase.ModelId, purchase.OrderDay, int.MaxValue, purchase.Directed, value, dailyModels, reservations);
            purchasedPerVisit[purchase.VisitId] = count + 1;
        }
        purchasedPerVisit.TryGetValue(value.LastVisitId, out var latestPurchased);
        if (latestPurchased > 0 && !value.LastVisitArrived)
            throw new InvalidOperationException("最新来访成交缺少到店凭据。");
        if (latestPurchased + value.Orders.Count(order => order.VisitId != "") > Limit)
            throw new InvalidOperationException("同一来访的冻结订单与成交数量超出五笔。");
    }

    private static Document Advance(Document source)
    { var next = Clone(source); next.Revision = checked(source.Revision + 1); return next; }
    private static Change Checked(Document value) { Validate(value); return new Change(value); }
    private static Order Find(Document source, string id) => source.Orders.SingleOrDefault(order => order.Id == id)
        ?? throw new InvalidOperationException("预订已不存在或身份已变化。");
    private static void Editable(Order order)
    { if (order.VisitId != "" || !order.AvailableModel) throw new InvalidOperationException("该预订当前不能修改或取消。"); }
    private static void Model(string kind, int tier)
    { _ = ServerOrderCatalog.Identifier(kind, tier); }
    private static void Reservation(string kind, int tier, string modelId, int day, int dueDay, bool directed, Document value,
        HashSet<string> dailyModels, HashSet<string> reservations)
    {
        if (!ServerOrderCatalog.SavedMatches(kind, tier, modelId))
            throw new InvalidOperationException("预订型号与配件档位无效。");
        if (!ServerOrderCatalog.IsComponent(kind))
        { if (day != -1 || directed) throw new InvalidOperationException("机器订单不应占用每日配件库存。"); return; }
        // A pending or purchased legacy T5 order keeps its original price source after
        // the catalog drops T5. Same-day lower-tier receipts still require their catalog row.
        if (day < 0 || dueDay <= day || !reservations.Add(day + ":" + (directed ? ServerOrderCatalog.Product(kind, modelId) : kind) + ":" + tier) ||
            (directed ? !(ServerOrderCatalog.IsDirected(ServerOrderCatalog.Product(kind, modelId), tier) ||
                tier == 5 && ServerOrderCatalog.WithdrawnVariant(modelId) != null) : day > value.CatalogDay ||
                day == value.CatalogDay && tier < 5 && (!dailyModels.Contains(kind + ":" + tier) ||
                    modelId != OfferedModel(value, kind, tier))))
            throw new InvalidOperationException("每日配件预订凭据无效或重复。");
    }
    private static void RequireVisit(string visit)
    { if (!Token(visit)) throw new InvalidOperationException("预订来访身份无效。"); }
    private static void RequireDay(int day)
    { if (day < 0) throw new InvalidOperationException("预订游戏日无效。"); }
    private static HashSet<string> Snapshot(IReadOnlyCollection<string> orderIds)
    {
        if (orderIds == null || orderIds.Count > Limit) throw new InvalidOperationException("订货快照最多五笔。");
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in orderIds)
            if (!Id(id) || !result.Add(id)) throw new InvalidOperationException("订货快照身份无效或重复。");
        if (result.Count != orderIds.Count) throw new InvalidOperationException("订货快照在读取时变化。");
        return result;
    }
    private static bool Id(string? value) => value != null && Guid.TryParseExact(value, "N", out var guid) &&
        guid != Guid.Empty && guid.ToString("N") == value;
    private static bool Token(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 256 &&
        value == value.Trim() && !value.Any(char.IsControl);
}
