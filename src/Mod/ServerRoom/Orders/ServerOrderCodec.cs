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
        foreach (var visit in Array(root, "DispatchedVisits"))
            if (visit.Type != JTokenType.String) throw new InvalidOperationException("预订来访身份不是字符串。");
        foreach (var order in Array(root, "Orders")) CheckReservation(order, "Id", "Kind", "Tier", "VisitId", "DueDay", "Placed", "OrderDay");
        foreach (var purchase in Array(root, "Purchased")) CheckReservation(purchase, "OrderId", "VisitId", "Kind", "Tier", "OrderDay");
        foreach (var model in Array(root, "Catalog")) CheckObject(model, "Kind", "Tier");
        var value = FormalServerRoomJson.Decode<ServerOrderRules.Document>(root);
        ServerOrderRules.Validate(value);
        if (value.Run != run)
            throw new InvalidOperationException("预订记录不属于当前 run 或档槽。");
        value.Slot = slot; // Preserve business history, rebind only the native save slot.
        return value;
    }

    internal static string Serialize(ServerOrderRules.Document value)
    { return FormalServerRoomJson.Serialize(value); }

    private static void CheckReservation(JToken value, params string[] required)
    {
        if (value is JObject record && record.Property("Directed") is JProperty directed)
        {
            if (directed.Value.Type != JTokenType.Boolean) throw new InvalidOperationException("定向预订标记无效。");
            required = required.Append("Directed").ToArray();
        }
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
