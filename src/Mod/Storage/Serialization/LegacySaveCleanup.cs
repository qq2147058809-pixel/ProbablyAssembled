using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace PCExpansion;

// COMPAT_SAVE_1412_CLEANUP: retire only these manufacturing reservations and the old handbook.
internal static class LegacySaveCleanup
{
    private const string Guide = "pcrepair.computer_build_guide";

    internal static bool Storage(JObject document)
    {
        if (!Integer(document["Version"], 2)) return false;
        var changed = document["Items"] is JArray items && Snapshots(items, records: true);
        if (document["Production"] is not JObject ledger || !Integer(ledger["Version"], 1) ||
            ledger["Machines"] is not JObject machines) return changed;
        foreach (var machine in machines.Properties())
        {
            if (machine.Value is not JObject state || state["Queue"] is not JArray queue) continue;
            foreach (var batch in queue.OfType<JObject>().Where(ObsoleteReservation).ToArray())
            {
                // Inputs and prepaid metal already left public custody. Removing the reservation is the whole transaction.
                batch.Remove();
                changed = true;
            }
        }
        return changed;
    }

    private static bool Integer(JToken? token, int value) =>
        token?.Type == JTokenType.Integer && JToken.DeepEquals(token, new JValue(value));

    private static bool ObsoleteReservation(JObject batch)
    {
        var revision = batch.Property("RecipeRevision");
        if (revision != null && !Integer(revision.Value, 2)) return false;
        return batch["Recipe"]?.Type == JTokenType.String && ProductionCatalog.TryFind((string)batch["Recipe"]!, out _) &&
            batch["Id"]?.Type == JTokenType.String && Guid.TryParseExact((string)batch["Id"]!, "N", out _) && batch["Count"]?.Type == JTokenType.Integer &&
            (long)batch["Count"]! > 0 && batch["Progress"]?.Type == JTokenType.Integer &&
            (long)batch["Progress"]! >= 0 && batch["Started"]?.Type == JTokenType.Boolean && batch["Inputs"] is JArray;
    }

    internal static bool Snapshots(JArray items, bool records)
    {
        var changed = false;
        foreach (var entry in items.OfType<JObject>().ToArray())
        {
            var item = records ? entry["Item"] as JObject : entry;
            if (item == null || !Integer(item["Version"], 2) || (string?)item["NativeTarget"] != NativeItemCodec.NativeTarget ||
                item["Nodes"] is not JArray nodes || item["Payload"]?["saveItems"] is not JArray native) continue;
            if (!nodes.OfType<JObject>().Any(n => (string?)n["Identifier"] == Guide)) continue;
            NativeItemCodec.Validate(item);
            if ((string?)item["Identifier"] == Guide && nodes.Count == 1 && Leaf((JObject)native[0]))
            {
                entry.Remove();
                changed = true;
            }
            else changed |= RemoveLeaves(native, nodes);
        }
        return changed;
    }

    internal static string NativeInventory(string raw)
    {
        if (string.IsNullOrEmpty(raw) || raw.IndexOf(Guide, StringComparison.Ordinal) < 0) return raw;
        var document = StoredJson.ParseObject(raw);
        return document["saveItems"] is JArray nodes && RemoveLeaves(nodes, null)
            ? document.ToString(Formatting.None) : raw;
    }

    private static bool Leaf(JObject node) => node["childItems"] is JArray children && children.Count == 0;

    private static bool RemoveLeaves(JArray native, JArray? extras)
    {
        // Native links use UUIDs, with the owning inventory position in the parallel list.
        // The first node is the inventory wrapper (or the snapshot root).
        var retired = new HashSet<long>();
        for (var i = native.Count - 1; i > 0; i--)
        {
            if (native[i] is not JObject node || (string?)node["identifier"] != Guide || !Leaf(node)) continue;
            var uuid = node["uuid"]!.Value<long>();
            if (!retired.Add(uuid)) throw new InvalidOperationException("旧手册节点身份重复。");
            native.RemoveAt(i);
            extras?.RemoveAt(i);
        }
        if (retired.Count == 0) return false;
        var linked = new HashSet<long>();
        foreach (var node in native.OfType<JObject>())
        {
            if (node["uuid"]?.Type == JTokenType.Integer && retired.Contains((long)node["uuid"]!))
                throw new InvalidOperationException("旧手册与保留节点身份重复。");
            if (node["childItems"] is not JArray children) continue;
            for (var i = children.Count - 1; i >= 0; i--)
            {
                var id = children[i]!.Value<long>();
                if (!retired.Contains(id)) continue;
                if (node["childItemInventoryNode"] is not JArray positions || positions.Count != children.Count || !linked.Add(id))
                    throw new InvalidOperationException("旧手册所属库存无法确认。");
                positions.RemoveAt(i);
                children.RemoveAt(i);
            }
        }
        if (!linked.SetEquals(retired)) throw new InvalidOperationException("旧手册所属库存缺失。");
        return true;
    }
}
