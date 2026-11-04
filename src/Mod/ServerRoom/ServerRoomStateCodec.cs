using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using static PCExpansion.ServerRoomState;

namespace PCExpansion;

// Only external module text is parsed and shape-checked. Trusted runtime
// candidates are already validated by their pure transition before encoding.
internal static class ServerRoomStateCodec
{
    internal const string SaveKey = "pcexpansion.server-room.v2";
    // Presence is supplied separately: a present null/empty/truncated entry is corruption.
    internal static Document? Load(bool keyPresent, string? raw, string run, int slot)
    {
        if (!Token(run) || slot < 0) throw new InvalidOperationException("机房存档会话无效。");
        if (!keyPresent) return null;
        if (string.IsNullOrEmpty(raw)) throw new InvalidOperationException("机房记录为空，保留原文。");
        return Parse(raw, run, slot);
    }

    internal static Document Parse(string raw, string run, int slot)
    {
        var parsed = FormalServerRoomJson.Parse(raw, 32);
        CheckRaw(parsed);
        var value = FormalServerRoomJson.Decode<Document>(parsed);
        ServerRoomState.Validate(value);
        if (value.Run != run || value.Slot != slot)
            throw new InvalidOperationException("机房记录不属于当前 run 或档槽。");
        return value;
    }

    internal static string Serialize(Document value)
    { return FormalServerRoomJson.Serialize(value); }

    private static bool Token(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 256 &&
        !value.Any(char.IsControl) && value == value.Trim();

    private static void CheckRaw(JToken root) => CheckShape(root, typeof(Document));

    // Every persisted property is mandatory, including nested fields. Defaults are for new games only.
    private static void CheckShape(JToken value, Type type)
    {
        var nullable = Nullable.GetUnderlyingType(type);
        if (nullable != null)
        {
            if (value.Type == JTokenType.Null) return;
            CheckShape(value, nullable); return;
        }
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
        {
            if (value is not JArray) throw new InvalidOperationException("机房列表字段无效。");
            foreach (var item in (JArray)value) CheckShape(item, type.GetGenericArguments()[0]);
            return;
        }
        if (type.IsPrimitive || type == typeof(decimal) || type == typeof(string)) return;
        if (value is not JObject) throw new InvalidOperationException("机房记录缺少对象。");
        var required = type.GetProperties().ToDictionary(property => property.Name, StringComparer.Ordinal);
        var fields = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in ((JObject)value).Properties())
        {
            if (!fields.Add(field.Name) || !required.TryGetValue(field.Name, out var property))
                throw new InvalidOperationException("机房字段重复或不支持：" + field.Name);
            CheckShape(field.Value, property.PropertyType);
        }
        // Only the paired, newly introduced collection fields may be absent in an existing 2.6 lease.
        if (type == typeof(Lease) && !fields.Contains(nameof(Lease.CollectionSource)) &&
            !fields.Contains(nameof(Lease.CollectionMultiplier)))
        {
            required.Remove(nameof(Lease.CollectionSource)); required.Remove(nameof(Lease.CollectionMultiplier));
        }
        if (fields.Count != required.Count) throw new InvalidOperationException("机房记录缺少必需字段。");
    }
}
