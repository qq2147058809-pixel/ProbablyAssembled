using System;
using PCExpansion.Logic.Collection;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PCExpansion.FormalR02;

namespace PCExpansion;

/// <summary>Shop receipts are separate from unique collection custody; an unsold offer owns no item.</summary>
internal static class CollectionShopsState
{
    internal const string Key = "shops.state";
    internal sealed class Document
    {
        public int Version { get; set; } = 1;
        public bool DoctorUnlocked { get; set; }
        public int VisitDay { get; set; } = -1;
        public string Visit { get; set; } = "";
        public bool Queued { get; set; }
        public List<Purchase> Purchases { get; set; } = new();
    }
    internal sealed class Purchase
    {
        public string Slug { get; set; } = "";
        public string Receipt { get; set; } = "";
        public string Phase { get; set; } = "prepared";
        public int Before { get; set; }
        public int Target { get; set; }
    }
    internal static void Validate(Document value)
    {
        if (value.Version != 1 || value.Purchases == null || value.Visit == null || value.VisitDay < -1 ||
            value.Visit.Length == 0 && (value.VisitDay != -1 || value.Queued) ||
            value.Visit.Length != 0 && (!Guid.TryParseExact(value.Visit, "N", out var visit) || visit == Guid.Empty || (value.VisitDay != 45 && !CollectionShopRules.VisitDue(value.VisitDay))))
            throw new InvalidOperationException("收藏商店来访凭据无效。");
        var slugs = new HashSet<string>(StringComparer.Ordinal);
        var receipts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var purchase in value.Purchases)
            if (purchase == null || !slugs.Add(purchase.Slug) || !receipts.Add(purchase.Receipt) ||
                !Guid.TryParseExact(purchase.Receipt, "N", out var receipt) || receipt == Guid.Empty ||
                purchase.Phase is not ("prepared" or "paid" or "complete") || purchase.Before < CollectionShopRules.Price(purchase.Slug) ||
                purchase.Target != (long)purchase.Before - CollectionShopRules.Price(purchase.Slug))
                throw new InvalidOperationException("收藏商店付款凭据无效。");
    }
    internal static string Write(Document value) { Validate(value); return WorkroomJson.Serialize(value); }
    internal static Document Read(string raw)
    {
        var json = StoredJson.Parse(raw);
        Exact(json, "Version", "DoctorUnlocked", "VisitDay", "Visit", "Queued", "Purchases");
        foreach (var purchase in json.Required("Purchases").Elements())
            Exact(purchase, "Slug", "Receipt", "Phase", "Before", "Target");
        var value = WorkroomJson.Deserialize<Document>(raw) ?? throw new JsonException("收藏商店记录为空。");
        Validate(value); return value;
    }
    private static void Exact(JToken value, params string[] names)
    {
        if (value.Type != JTokenType.Object) throw new JsonException("收藏商店记录不是对象。");
        var expected = new HashSet<string>(names, StringComparer.Ordinal);
        foreach (var property in value.Properties())
            if (!expected.Remove(property.Name)) throw new JsonException("收藏商店存在重复或未知字段。");
        if (expected.Count != 0) throw new JsonException("收藏商店缺字段。");
    }
}
