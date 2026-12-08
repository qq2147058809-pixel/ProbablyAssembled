using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PCExpansion;

/// <summary>The daily selection contains complete intact components, never sub-parts or cases.</summary>
internal static class ServerOrderCatalog
{
    internal const int DailyCount = 10, DirectedStartDay = 45;
    internal static readonly IReadOnlyList<string> EquipmentKinds = Array.AsReadOnly(new[] { "batch_service_tool", "deep_disassembly_module", "component_scanner", "case_former", "parts_mill", "chip_packager" });
    internal static bool IsEquipment(string? kind) => EquipmentKinds.Contains(kind, StringComparer.Ordinal);
    internal static long EquipmentPrice(string kind) => kind switch
    { "batch_service_tool" => 120, "deep_disassembly_module" => 300, "component_scanner" => 1200, "case_former" => 1600, "parts_mill" => 2000, "chip_packager" => 3000, _ => throw new InvalidOperationException("设备型号无效。") };
    private static readonly string[] kinds = {
        "component_cpu", "component_gpu", "component_ram", "component_hdd",
        "component_motherboard", "component_psu", "component_fan", "component_cooler"
    };
    internal sealed class Model
    {
        public Model() { }
        public string Kind { get; set; } = "";
        public int Tier { get; set; }
        public string ModelId { get; set; } = "";
        internal string Key => Kind + ":" + Tier;
    }
    internal static bool IsComponent(string? kind) => kinds.Contains(kind, StringComparer.Ordinal) || Variant(kind) != null;

    // A model-specific row uses the registered intact ID for display and delivery.
    // The saved Kind remains the original category, including on legacy orders.
    internal static ComponentCatalog.Item? Variant(string? id)
    {
        if (id == null || !id.StartsWith("pcrepair.", StringComparison.Ordinal)) return null;
        var item = ComponentCatalog.Find(id);
        return item is { Broken: false } && !item.Owner.IsCase && !item.Model.IsLegacy && item.Id == id ? item : null;
    }
    internal static bool Matches(string kind, int tier, string modelId) => modelId == "" ? Variant(kind) == null :
        Variant(modelId) is { } item && item.Tier == tier && item.Owner.Stem == kind;
    internal static (ComponentCatalog.Type Owner, int Tier)? WithdrawnVariant(string? id) =>
        !ComponentCatalog.AmdEnabled && id != null &&
        (id.StartsWith(ComponentCatalog.AmdCpuPrefix, StringComparison.Ordinal) || id.StartsWith(ComponentCatalog.AmdBoardPrefix, StringComparison.Ordinal)) &&
        !id.EndsWith("_broken", StringComparison.Ordinal) ? ComponentCatalog.FindSaved(id) : null;
    internal static bool SavedMatches(string kind, int tier, string modelId) => Matches(kind, tier, modelId) ||
        WithdrawnVariant(modelId) is { } model && model.Owner.Stem == kind && model.Tier == tier;
    internal static string Category(string product) => Variant(product)?.Owner.Stem ?? product;
    internal static string Product(string kind, string modelId) => modelId == "" ? kind : modelId;
    internal static bool IsDirected(string? kind, int tier) => tier == 5 && (kinds.Contains(kind, StringComparer.Ordinal) || Variant(kind) is { Tier: 5, Model.Platform: not null });
    internal static IEnumerable<Model> DirectedModels()
    {
        foreach (var kind in kinds)
        {
            yield return new Model { Kind = kind, Tier = 5 };
            if (!ComponentCatalog.AmdEnabled || kind is not ("component_cpu" or "component_motherboard")) continue;
            var owner = ComponentCatalog.Find(Identifier(kind, 5))!.Owner;
            foreach (var model in ComponentCatalog.ModelsFor(owner, 5).Where(model => model.Platform != null))
                yield return new Model { Kind = kind, Tier = 5, ModelId = model.IntactId };
        }
    }

    internal static string Identifier(string kind, int tier)
    {
        if (tier is < 1 or > 5) throw new InvalidOperationException("预订档位无效。");
        if (IsEquipment(kind))
        {
            if (tier != 1) throw new InvalidOperationException("设备预订不分档位。");
            return "pcrepair." + kind;
        }
        if (Variant(kind) is { } item && item.Tier == tier) return item.Id;
        if (kinds.Contains(kind, StringComparer.Ordinal)) return "pcrepair." + kind + "_t" + tier;
        if (kind is "mining" or "server") return "pcrepair." + (kind == "mining" ? "mining_case" : "server_case") + "_t" + tier;
        throw new InvalidOperationException("预订型号无效。");
    }
    internal static IReadOnlyList<Model> Pick(Random random)
    {
        var pool = kinds.SelectMany(kind => Enumerable.Range(1, 4).Select(tier => new Model { Kind = kind, Tier = tier })).ToArray();
        for (var i = pool.Length - 1; i > 0; i--)
        { var index = random.Next(i + 1); (pool[i], pool[index]) = (pool[index], pool[i]); }
        var rows = pool.Take(DailyCount).ToArray();
        foreach (var row in rows)
        {
            var type = ComponentCatalog.Find(Identifier(row.Kind, row.Tier))!.Owner;
            var chosen = ComponentCatalog.PickModel(type, row.Tier, random.Next);
            if (!chosen.IsLegacy) row.ModelId = chosen.IntactId;
        }
        return rows;
    }
    internal static IReadOnlyList<Model> ForDay(string run, int slot, int day)
    {
        if (string.IsNullOrWhiteSpace(run) || slot < 0 || day < 0) throw new InvalidOperationException("每日配件目录会话无效。");
        // Stable seed also protects reloads of a same-day save made before the
        // first catalog publication. The published selection remains authoritative.
        var identity = run + "\0" + slot.ToString(CultureInfo.InvariantCulture) + "\0" + day.ToString(CultureInfo.InvariantCulture);
        uint seed = 2166136261;
        foreach (var character in identity) seed = unchecked((seed ^ character) * 16777619);
        return Pick(new Random(unchecked((int)seed)));
    }
}
