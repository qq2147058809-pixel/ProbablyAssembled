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
        CheckObject(root, "Version", "Run", "Slot", "Revision", "LastVisitId", "LastVisitDay", "LastVisitArrived",
            "DispatchedVisits", "Orders", "Purchased", "CatalogDay", "Catalog");
        var version = root["Version"];
        if (version?.Type != JTokenType.Integer || ((int)version != 2 && (int)version != ServerOrderRules.Version))
            throw new InvalidOperationException("预订记录版本无效。");
        var legacy = (int)version == 2;
        foreach (var visit in Array(root, "DispatchedVisits"))
            if (visit.Type != JTokenType.String) throw new InvalidOperationException("预订来访身份不是字符串。");
        foreach (var order in Array(root, "Orders")) CheckReservation(order, legacy, "Id", "Kind", "Tier", "VisitId", "DueDay", "Placed", "OrderDay");
        foreach (var purchase in Array(root, "Purchased")) CheckReservation(purchase, legacy, "OrderId", "VisitId", "Kind", "Tier", "OrderDay");
        foreach (var model in Array(root, "Catalog")) CheckProduct(model, legacy, "Kind", "Tier");
        var value = FormalServerRoomJson.Decode<ServerOrderRules.Document>(root);
        value.UpgradedFromV2 = legacy;
        value.Version = ServerOrderRules.Version;
        ServerOrderRules.Validate(value);
        if (value.Run != run)
            throw new InvalidOperationException("预订记录不属于当前 run 或档槽。");
        value.Slot = slot; // Preserve business history, rebind only the native save slot.
        return value;
    }

    internal static string Serialize(ServerOrderRules.Document value)
    { return FormalServerRoomJson.Serialize(value); }

    private static void CheckReservation(JToken value, bool legacy, params string[] required)
    {
        var directed = (value as JObject)?.Property("Directed");
        if (directed != null && directed.Value.Type != JTokenType.Boolean)
            throw new InvalidOperationException("定向预订标记无效。");
        if (!legacy || directed != null) required = required.Append("Directed").ToArray();
        CheckProduct(value, legacy, required);
    }

    private static void CheckProduct(JToken value, bool legacy, params string[] required)
    {
        // Published v2 had only category and tier. Every v3 row carries its model field.
        if (!legacy)
            required = required.Append("ModelId").ToArray();
        CheckObject(value, required);
    }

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
