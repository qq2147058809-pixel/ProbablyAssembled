using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PCExpansion.FormalR02;
using PCExpansion.Logic.Collection;

namespace PCExpansion;

/// <summary>Visit facts and sale receipts for the collection merchants.</summary>
internal static class CollectionShopsState
{
    internal const string Key = "shops.state";
    private const int CurrentVersion = 3;

    internal enum VisitKind { None, Gift, Sale, LegacyGift, RetiredSale }

    [Flags]
    internal enum Stock { None = 0, Coprocessor = 1, Hat = 2, ProductionMachine = 4 }

    internal sealed class Document
    {
        public int Version { get; set; } = CurrentVersion;
        public int PropertyDay { get; set; } = -1;
        public int FirstSaleDay { get; set; } = -1;
        public int VisitDay { get; set; } = -1;
        public string Visit { get; set; } = "";
        public VisitKind Kind { get; set; }
        public bool Queued { get; set; }
        public bool Arrived { get; set; }
        public bool Departed { get; set; }
        public bool GiftAttempted { get; set; }
        public int GiftAttemptDay { get; set; } = -1;
        public bool GiftWaitForSale { get; set; }
        public Stock Offers { get; set; }
        public bool SellingStarted { get; set; }
        public List<Purchase> Purchases { get; set; } = new();
        public List<WholesalePurchase> WholesalePurchases { get; set; } = new();
    }

    internal sealed class Purchase
    {
        public string Slug { get; set; } = "";
        public string Receipt { get; set; } = "";
        public string Phase { get; set; } = "prepared";
        public int Before { get; set; }
        public int Target { get; set; }
        public string Visit { get; set; } = "";
        public int? NativeId { get; set; }
    }

    internal sealed class WholesalePurchase
    {
        public string Visit { get; set; } = "";
        public string Receipt { get; set; } = "";
        public int Before { get; set; }
        public int Target { get; set; }
        public List<WholesaleItem> Items { get; set; } = new();
    }

    internal sealed class WholesaleItem
    {
        public string Slug { get; set; } = "";
        public int NativeId { get; set; }
    }

    internal static void Validate(Document value)
    {
        var validSchedule = value.PropertyDay == -1 ? value.FirstSaleDay == -1 :
            value.PropertyDay >= 0 && ((long)value.FirstSaleDay - value.PropertyDay is 1 or 8);
        var validVisit = value.Kind switch
        {
            VisitKind.None => value.Visit == "" && value.VisitDay == -1 && !value.Queued && !value.Departed && !value.GiftAttempted,
            VisitKind.LegacyGift => IsReceipt(value.Visit) && value.VisitDay == 45,
            VisitKind.RetiredSale => IsReceipt(value.Visit) && CollectionShopRules.VisitDue(value.VisitDay, 70),
            VisitKind.Gift => IsReceipt(value.Visit) && value.PropertyDay >= 0 && value.VisitDay > value.PropertyDay &&
                !CollectionShopRules.VisitDue(value.VisitDay, value.FirstSaleDay),
            VisitKind.Sale => IsReceipt(value.Visit) && CollectionShopRules.VisitDue(value.VisitDay, value.FirstSaleDay),
            _ => false
        };
        const Stock allStock = Stock.Coprocessor | Stock.Hat | Stock.ProductionMachine;
        if (value.Version != CurrentVersion || !validSchedule || !validVisit || value.Purchases == null || value.WholesalePurchases == null ||
            value.GiftAttemptDay < -1 ||
            value.SellingStarted && (value.Kind != VisitKind.Sale || !value.Arrived) ||
            value.Arrived && value.Kind is not (VisitKind.Gift or VisitKind.Sale) ||
            value.Kind == VisitKind.Sale && value.Arrived != (value.Offers != Stock.None) ||
            value.Offers != Stock.None && (value.Kind != VisitKind.Sale || (value.Offers & ~allStock) != 0 ||
                (value.Offers & Stock.Coprocessor) == 0))
            throw new InvalidOperationException("收藏商店来访凭据无效。");

        var slugs = new HashSet<string>(StringComparer.Ordinal);
        var receipts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var purchase in value.Purchases)
        {
            if (purchase == null || !slugs.Add(purchase.Slug) || !IsReceipt(purchase.Receipt) || !receipts.Add(purchase.Receipt) ||
                !ValidPurchase(value, purchase))
                throw new InvalidOperationException("收藏商店付款凭据无效。");
        }
        foreach (var order in value.WholesalePurchases)
            if (!ValidWholesalePurchase(value, order, slugs, receipts))
                throw new InvalidOperationException("阿夜整批成交凭据无效。");
    }

    private static bool ValidWholesalePurchase(Document value, WholesalePurchase? order, HashSet<string> slugs, HashSet<string> receipts)
    {
        if (order == null || !IsReceipt(order.Visit) || !IsReceipt(order.Receipt) || !receipts.Add(order.Receipt) ||
            order.Target < 0 || order.Before < order.Target || order.Items == null || order.Items.Count == 0)
            return false;
        var current = order.Visit == value.Visit;
        if (current && value.Kind != VisitKind.Sale) return false;

        var items = new HashSet<string>(StringComparer.Ordinal);
        var nativeIds = new HashSet<int>();
        foreach (var item in order.Items)
        {
            if (item == null || item.Slug != CollectionShopRules.Hat && !CollectionShopRules.Replenishes(item.Slug) ||
                !items.Add(item.Slug) || !nativeIds.Add(item.NativeId) ||
                (current || item.Slug == CollectionShopRules.Hat) && !slugs.Add(item.Slug)) return false;
        }
        return current || items.Contains(CollectionShopRules.Hat);
    }

    private static bool ValidPurchase(Document value, Purchase purchase)
    {
        if (purchase.Phase == "native")
            return purchase.NativeId.HasValue && purchase.Target >= 0 && purchase.Before >= purchase.Target &&
                IsReceipt(purchase.Visit) &&
                (purchase.Slug == CollectionShopRules.Hat || CollectionShopRules.Replenishes(purchase.Slug) &&
                    value.Kind == VisitKind.Sale && purchase.Visit == value.Visit);
        if (purchase.NativeId.HasValue || purchase.Before < CollectionShopRules.Price(purchase.Slug) ||
            purchase.Target != (long)purchase.Before - CollectionShopRules.Price(purchase.Slug)) return false;
        if (purchase.Visit == "")
            return !CollectionShopRules.Replenishes(purchase.Slug) && (purchase.Phase is "prepared" or "paid" or "complete");
        return IsReceipt(purchase.Visit) && purchase.Slug != CollectionShopRules.DoctorOriginal &&
            (purchase.Phase is "reserved" or "delivered" or "unknown" or "complete") &&
            (!CollectionShopRules.Replenishes(purchase.Slug) || value.Kind == VisitKind.Sale && purchase.Visit == value.Visit);
    }

    internal static string Write(Document value) { Validate(value); return WorkroomJson.Serialize(value); }

    internal static Document Read(string raw)
    {
        var json = StoredJson.Parse(raw);
        var version = json.Required("Version");
        if (version.Type != JTokenType.Integer) throw new JsonException("收藏商店版本无效。");
        var versionNumber = version.Value<int>();
        if (versionNumber is < 1 or > CurrentVersion) throw new JsonException("收藏商店版本不受支持。");
        var hasNativeSales = versionNumber == CurrentVersion;
        const JTokenType integer = JTokenType.Integer, text = JTokenType.String, boolean = JTokenType.Boolean;
        if (versionNumber == 1)
            Exact(json, ("Version", integer), ("DoctorUnlocked", boolean), ("VisitDay", integer),
                ("Visit", text), ("Queued", boolean), ("Purchases", JTokenType.Array));
        else
        {
            var fields = new List<(string Name, JTokenType Type)>
            {
                ("Version", integer), ("PropertyDay", integer), ("FirstSaleDay", integer),
                ("VisitDay", integer), ("Visit", text), ("Kind", integer), ("Queued", boolean), ("Arrived", boolean), ("Departed", boolean),
                ("GiftAttempted", boolean), ("GiftAttemptDay", integer), ("GiftWaitForSale", boolean),
                ("Offers", integer), ("Purchases", JTokenType.Array)
            };
            if (hasNativeSales)
            {
                fields.Add(("SellingStarted", boolean));
                fields.Add(("WholesalePurchases", JTokenType.Array));
            }
            Exact(json, fields.ToArray());
        }
        foreach (var purchase in json.Required("Purchases").Elements())
        {
            var fields = new List<(string Name, JTokenType Type)>
                { ("Slug", text), ("Receipt", text), ("Phase", text), ("Before", integer), ("Target", integer) };
            if (versionNumber >= 2) fields.Add(("Visit", text));
            if (hasNativeSales)
            {
                var nativeId = purchase.Required("NativeId").Type;
                if (nativeId is not (JTokenType.Integer or JTokenType.Null))
                    throw new JsonException("收藏商店实物身份格式无效。");
                fields.Add(("NativeId", nativeId));
            }
            Exact(purchase, fields.ToArray());
        }

        if (hasNativeSales)
            foreach (var order in json.Required("WholesalePurchases").Elements())
            {
                Exact(order, ("Visit", text), ("Receipt", text), ("Before", integer), ("Target", integer), ("Items", JTokenType.Array));
                foreach (var item in order.Required("Items").Elements())
                    Exact(item, ("Slug", text), ("NativeId", integer));
            }

        var value = json.ToObject<Document>(JsonSerializer.Create(WorkroomJson.Settings)) ??
            throw new JsonException("收藏商店记录为空。");
        if (versionNumber == 1)
        {
            if (value.Visit.Length == 0 ? value.VisitDay != -1 || value.Queued :
                !IsReceipt(value.Visit) || value.VisitDay != 45 && !CollectionShopRules.VisitDue(value.VisitDay, 70))
                throw new JsonException("旧收藏商店来访凭据无效。");

            if (value.VisitDay == 45)
                value.Kind = VisitKind.LegacyGift;
            else if (value.VisitDay >= 70)
                value.Kind = VisitKind.RetiredSale;
        }
        value.Version = CurrentVersion;
        Validate(value);
        return value;
    }

    private static bool IsReceipt(string? value) => Guid.TryParseExact(value, "N", out var receipt) && receipt != Guid.Empty;

    private static void Exact(JToken value, params (string Name, JTokenType Type)[] fields)
    {
        if (value is not JObject record || record.Count != fields.Length)
            throw new JsonException("收藏商店记录字段数量无效。");
        foreach (var field in fields)
            if (record[field.Name]?.Type != field.Type)
                throw new JsonException("收藏商店记录字段缺失或类型无效：" + field.Name);
    }
}
