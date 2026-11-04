using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace PCExpansion;

// Strict external orders.v2 envelope. Runtime candidates are already checked
// by the pure transition; serialization never clones/parses the published graph.
internal static class ServerOrderCodec
{
    internal const string SaveKey = "pcexpansion.server-room.orders.v2";
    internal static ServerOrderRules.Document? Load(bool present, string? raw, string run, int slot)
    {
        if (!Token(run) || slot < 0) throw new InvalidOperationException("预订存档会话无效。");
        if (!present) return null;
        if (string.IsNullOrEmpty(raw)) throw new InvalidOperationException("预订记录为空，保留原文。");
        return Parse(raw!, run, slot);
    }

    internal static ServerOrderRules.Document Parse(string raw, string run, int slot)
    {
        var root = FormalServerRoomJson.Parse(raw, 16);
        // Two explicit current-v2 layouts: the existing machine-only envelope,
        // or the complete extended envelope. Partial extensions are rejected.
        var extended = root is JObject extendedRoot && extendedRoot.Property("CatalogDay", StringComparison.Ordinal) != null;
        var fields = new[] { "Version", "Run", "Slot", "Revision", "LastVisitId", "LastVisitDay", "LastVisitArrived", "DispatchedVisits", "Orders", "Purchased" };
        CheckObject(root, extended ? fields.Concat(new[] { "CatalogDay", "Catalog" }).ToArray() : fields);
        foreach (var visit in Array(root, "DispatchedVisits"))
            if (visit.Type != JTokenType.String) throw new InvalidOperationException("预订来访身份不是字符串。");
        foreach (var order in Array(root, "Orders")) CheckObject(order, extended ? new[] { "Id", "Kind", "Tier", "VisitId", "DueDay", "Placed", "OrderDay" } : new[] { "Id", "Kind", "Tier", "VisitId", "DueDay", "Placed" });
        foreach (var purchase in Array(root, "Purchased")) CheckObject(purchase, extended ? new[] { "OrderId", "VisitId", "Kind", "Tier", "OrderDay" } : new[] { "OrderId", "VisitId" });
        if (extended) foreach (var model in Array(root, "Catalog")) CheckObject(model, "Kind", "Tier");
        var value = FormalServerRoomJson.Decode<ServerOrderRules.Document>(root);
        ServerOrderRules.Validate(value);
        if (!extended && (value.Orders.Count > ServerOrderRules.OriginalLimit || value.Orders.Any(order => ServerOrderCatalog.IsComponent(order.Kind)) ||
            value.Purchased.GroupBy(purchase => purchase.VisitId).Any(group => group.Count() > ServerOrderRules.OriginalLimit) ||
            value.Purchased.Count(purchase => purchase.VisitId == value.LastVisitId) + value.Orders.Count(order => order.VisitId != "") > ServerOrderRules.OriginalLimit))
            throw new InvalidOperationException("原机箱预订封套包含扩展订单。");
        if (value.Run != run || value.Slot != slot)
            throw new InvalidOperationException("预订记录不属于当前 run 或档槽。");
        return value;
    }

    internal static string Serialize(ServerOrderRules.Document value)
    { return FormalServerRoomJson.Serialize(value); }

    private static bool Token(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 256 &&
        value == value.Trim() && !value.Any(char.IsControl);
    private static IEnumerable<JToken> Array(JToken owner, string name)
    {
        var value = owner[name] ?? throw new InvalidOperationException("预订列表缺少字段：" + name);
        if (value is not JArray) throw new InvalidOperationException("预订列表字段无效：" + name);
        return (JArray)value;
    }
    private static void CheckObject(JToken value, params string[] required)
    {
        if (value is not JObject) throw new InvalidOperationException("预订记录缺少对象。");
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in ((JObject)value).Properties())
            if (!names.Add(field.Name) || !required.Contains(field.Name, StringComparer.Ordinal))
                throw new InvalidOperationException("预订字段重复或不支持：" + field.Name);
        if (names.Count != required.Length || required.Any(name => !names.Contains(name)))
            throw new InvalidOperationException("预订记录缺少必需字段。");
    }
}
