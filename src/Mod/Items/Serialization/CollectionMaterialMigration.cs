using Newtonsoft.Json.Linq;

namespace PCExpansion;

internal static class CollectionMaterialMigration
{
    private const string TypeStringTag = "ITEM_TYPE_STRING";

    // The caller owns this private graph and has already validated the native node pairing.
    internal static bool NormalizeSnapshot(JObject snapshot)
    {
        var nodes = (JArray)snapshot["Nodes"]!;
        var nativeNodes = (JArray)snapshot["Payload"]!["saveItems"]!;
        var changed = false;
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = (JObject)nodes[i];
            if (CollectionCatalog.Find((string?)node["Identifier"]) != null)
                changed |= NormalizeNode(node, (JObject)nativeNodes[i]);

            foreach (JObject item in (JArray)node["SlotItems"]!)
                changed |= NormalizeSnapshot(item);

            if (node["Composition"] is JArray composition)
                foreach (JObject item in composition)
                    changed |= NormalizeSnapshot(item);

            if (node["Machine"] is JObject machine)
            {
                changed |= NormalizeSnapshot((JObject)machine["Body"]!);
                foreach (JObject part in (JArray)machine["Parts"]!)
                    changed |= NormalizeSnapshot((JObject)part["Item"]!);
            }
        }
        return changed;
    }

    private static bool NormalizeNode(JObject node, JObject native)
    {
        var changed = RemoveMaterialTags((JObject)node["State"]!);
        changed |= RemoveMaterialTags((JObject)node["ModifiedState"]!);

        var types = (JArray)native["itemTypes"]!;
        for (var i = types.Count - 1; i >= 0; i--)
        {
            if ((string?)types[i] != CollectionItemDefinitions.MaterialType) continue;
            types.RemoveAt(i);
            changed = true;
        }

        // Unity serializes the base tag dictionary as two parallel arrays.
        var keys = (JArray)native["_keys"]!;
        var values = (JArray)native["_values"]!;
        for (var i = keys.Count - 1; i >= 0; i--)
        {
            var key = (string?)keys[i];
            var remove = key is CollectionItemDefinitions.MaterialType or CollectionItemDefinitions.MaterialTag ||
                key == TypeStringTag && HasMaterialTagValue(values[i]);
            if (!remove) continue;
            keys.RemoveAt(i);
            values.RemoveAt(i);
            changed = true;
        }
        return changed;
    }

    private static bool RemoveMaterialTags(JObject state)
    {
        var changed = state.Remove(CollectionItemDefinitions.MaterialType);
        changed |= state.Remove(CollectionItemDefinitions.MaterialTag);
        if (HasMaterialTagValue(state[TypeStringTag]))
            changed |= state.Remove(TypeStringTag);
        return changed;
    }

    private static bool HasMaterialTagValue(JToken? fields) =>
        fields is JObject tag && tag["internalValueString"] is JValue { Type: JTokenType.String, Value: string value } &&
        value == CollectionItemDefinitions.MaterialTag;
}
