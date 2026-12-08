using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion.Logic.Workroom;

internal sealed class ComponentRecipe
{
    internal readonly string Key, Stem;
    internal readonly int BoardWidth, BoardHeight;
    internal readonly IReadOnlyList<string> Kinds;
    private readonly Dictionary<string, int[]> quantities;
    internal ComponentRecipe(string key, string stem, int width, int height, string[] kinds, int[][] defaults)
    {
        Key = key; Stem = stem; BoardWidth = width; BoardHeight = height;
        Kinds = Array.AsReadOnly((string[])kinds.Clone());
        quantities = kinds.Select((kind, i) => new { kind, value = (int[])defaults[i].Clone() })
            .ToDictionary(entry => entry.kind, entry => entry.value, StringComparer.Ordinal);
    }
    internal int MaxCount(string kind) => kind == "memory" || Key == "psu" && kind == "power" ? 6 :
        kind == "flash" ? 4 : quantities.ContainsKey(kind) ? 1 : 0;
    internal int MinCount(string kind) => quantities.ContainsKey(kind) ? 1 : 0;
    internal int DefaultCount(string kind, int tier) => tier >= 1 && tier <= 5 &&
        quantities.TryGetValue(kind, out var value) ? value[tier - 1] : 0;
    internal bool PerformanceKind(string kind) => kind is "core" or "controller" or "power" or "rotor" or "thermal";
    internal int DamageWeight(string kind) => kind switch
    { "core" or "memory" or "controller" or "flash" => 3, "power" or "rotor" or "thermal" => 2, _ => 1 };
}
internal sealed class ComponentDefinition
{
    internal readonly ComponentRecipe Family;
    internal readonly string Kind, Identifier, Specification;
    internal readonly int Tier, CapacityGB, ProcessingTier;
    internal ComponentDefinition(ComponentRecipe family, string kind, string id, string spec, int tier, int capacity, int processing)
    { Family = family; Kind = kind; Identifier = id; Specification = spec; Tier = tier; CapacityGB = capacity; ProcessingTier = processing; }
}
internal static class ComponentRecipes
{
    private static int[] Ones() => new[] { 1, 1, 1, 1, 1 };
    internal static readonly IReadOnlyList<ComponentRecipe> All = Array.AsReadOnly(new[]
    {
        new ComponentRecipe("gpu", "component_gpu", 2, 4, new[] { "body", "core", "memory" }, new[] { Ones(), Ones(), new[] { 2, 2, 3, 4, 4 } }),
        new ComponentRecipe("ram", "component_ram", 1, 3, new[] { "body", "memory" }, new[] { Ones(), new[] { 2, 2, 2, 3, 4 } }),
        new ComponentRecipe("ssd", "component_hdd", 3, 1, new[] { "body", "controller", "flash" }, new[] { Ones(), Ones(), new[] { 1, 2, 2, 4, 4 } }),
        new ComponentRecipe("psu", "component_psu", 2, 2, new[] { "body", "power" }, new[] { Ones(), new[] { 1, 2, 2, 3, 5 } }),
        new ComponentRecipe("fan", "component_fan", 2, 2, new[] { "body", "rotor" }, new[] { Ones(), Ones() }),
        new ComponentRecipe("cooler", "component_cooler", 2, 2, new[] { "body", "thermal", "fan" }, new[] { Ones(), Ones(), Ones() })
    });
    internal static readonly IReadOnlyList<ComponentDefinition> Definitions = Build();
    private static readonly Dictionary<string, ComponentDefinition> byId = Index();
    internal static ComponentRecipe Family(string key) => All.First(value => value.Key == key);
    private static IReadOnlyList<ComponentDefinition> Build()
    {
        var result = new List<ComponentDefinition>();
        void Common(string key, string kind, string spec, int capacity, int processing = 1)
        {
            var id = "pcrepair." + key + "_" + kind + (spec.Length == 0 ? "" : "_" + spec);
            result.Add(new ComponentDefinition(Family(key), kind, id, spec, 0, capacity, processing));
        }
        void Core(string key, string kind)
        {
            for (var tier = 1; tier <= 5; tier++)
                result.Add(new ComponentDefinition(Family(key), kind, "pcrepair." + key + "_" + kind + "_t" + tier, "", tier, 0, tier));
        }
        foreach (var family in All) Common(family.Key, "body", "", 0);
        Core("gpu", "core"); Core("ssd", "controller"); Core("psu", "power"); Core("fan", "rotor"); Core("cooler", "thermal");
        Common("gpu", "memory", "4gb", 4); Common("gpu", "memory", "8gb", 8, 3);
        Common("ram", "memory", "4gb", 4); Common("ram", "memory", "8gb", 8); Common("ram", "memory", "16gb", 16, 3);
        Common("ssd", "flash", "256gb", 256); Common("ssd", "flash", "512gb", 512); Common("ssd", "flash", "1024gb", 1024, 3);
        Common("cooler", "fan", "standard", 0); Common("cooler", "fan", "enhanced", 0, 3);
        var gpuType = ComponentCatalog.All.Single(type => type.Tag == ComponentCatalog.GpuTag);
        for (var tier = 1; tier <= ComponentCatalog.TierCount; tier++)
            foreach (var model in ComponentCatalog.ModelsFor(gpuType, tier).Where(model => !model.IsLegacy))
                result.Add(new ComponentDefinition(Family("gpu"), "core", model.Gpu!.CoreId, "", tier, 0, tier));
        return Array.AsReadOnly(result.ToArray());
    }
    private static Dictionary<string, ComponentDefinition> Index()
    {
        var result = new Dictionary<string, ComponentDefinition>(StringComparer.Ordinal);
        foreach (var definition in Definitions)
        { result.Add(definition.Identifier, definition); result.Add(definition.Identifier + "_broken", definition); }
        return result;
    }
    internal static bool TryPart(string id, out ComponentDefinition definition) => byId.TryGetValue(id, out definition!);
    internal static ComponentDefinition Definition(string id) => byId.TryGetValue(id, out var result) ? result :
        throw new InvalidOperationException("Unknown component definition.");
    internal static ComponentDefinition DefaultPart(ComponentRecipe family, string kind, int tier)
    {
        if (family.Key == "psu" && kind == "power") return Definition(PartId(family, kind, tier <= 2 ? 1 : 2));
        string? spec = (family.Key, kind) switch
        {
            (_, "body") => "",
            ("gpu", "memory") => (tier == 5 ? 8 : 4) + "gb",
            ("ram", "memory") => (tier == 1 ? 4 : tier == 2 ? 8 : 16) + "gb",
            ("ssd", "flash") => (tier <= 2 ? 256 : tier <= 4 ? 512 : 1024) + "gb",
            ("cooler", "fan") => tier <= 3 ? "standard" : "enhanced",
            _ => null
        };
        return Definition(spec == null ? PartId(family, kind, tier) :
            "pcrepair." + family.Key + "_" + kind + (spec.Length == 0 ? "" : "_" + spec));
    }
    internal static IEnumerable<ComponentDefinition> FactoryParts(ComponentRecipe family, int tier, ComponentCatalog.Model? model)
    {
        if (model?.Gpu is { } gpu)
        {
            yield return Definition("pcrepair.gpu_body");
            yield return Definition(gpu.CoreId);
            var memory = Definition("pcrepair.gpu_memory_" + gpu.MemoryModuleGB + "gb");
            for (var index = 0; index < gpu.ModuleCount; index++) yield return memory;
            yield break;
        }
        foreach (var kind in family.Kinds)
            for (var index = 0; index < family.DefaultCount(kind, tier); index++)
                yield return DefaultPart(family, kind, tier);
    }
    internal static string PartId(ComponentRecipe family, string kind, int tier) => "pcrepair." + family.Key + "_" + kind + "_t" + tier;
    internal static string WholeId(ComponentRecipe family, int tier, bool broken) => "pcrepair." + family.Stem + "_t" + tier + (broken ? "_broken" : "");
    internal static string Slot(ComponentRecipe family, string kind, int index = 0) =>
        family.Key + "." + kind + (family.MaxCount(kind) > 1 && !(family.Key == "psu" && kind == "power" && index == 0) ? "." + index : "");
    internal static IEnumerable<string> Slots(ComponentRecipe family)
    {
        foreach (var kind in family.Kinds)
            for (var index = 0; index < family.MaxCount(kind); index++) yield return Slot(family, kind, index);
    }
    internal static bool FitsSlot(ComponentDefinition definition, string slot) =>
        Enumerable.Range(0, definition.Family.MaxCount(definition.Kind)).Any(index => Slot(definition.Family, definition.Kind, index) == slot);
    internal static int RamTier(long capacity) => capacity < 16 ? 1 : capacity < 32 ? 2 : capacity < 48 ? 3 : capacity < 64 ? 4 : 5;
    internal static int PsuWatts(int tier) => tier switch
    { 1 => 100, 2 => 200, 3 => 400, 4 => 600, 5 => 1000, _ => throw new ArgumentOutOfRangeException(nameof(tier)) };
    internal static int PsuTier(long watts) => watts < 200 ? 1 : watts < 400 ? 2 : watts < 600 ? 3 : watts < 1000 ? 4 : 5;
    internal static long StandardWholeValue(ComponentRecipe family, int tier, IReadOnlyDictionary<string, long> prices) =>
        family.Kinds.Sum(kind => checked(prices[DefaultPart(family, kind, tier).Identifier] * family.DefaultCount(kind, tier)));
    internal static long PartValue(ComponentRecipe family, string kind, int tier, long total, IReadOnlyDictionary<string, long> prices)
    {
        if (total < 0) throw new ArgumentOutOfRangeException(nameof(total));
        return (long)((decimal)prices[DefaultPart(family, kind, tier).Identifier] * total / StandardWholeValue(family, tier, prices));
    }
    internal static long MaximumWholeValue(ComponentRecipe family, int tier, IReadOnlyDictionary<string, long> prices)
    {
        if (family.Key == "psu")
        {
            long maximum = 0;
            var body = prices["pcrepair.psu_body"];
            void Visit(int groupTier, int count, long watts, long value)
            {
                if (groupTier > 5)
                { if (count > 0 && PsuTier(watts) == tier) maximum = Math.Max(maximum, checked(body + value)); return; }
                var price = prices[PartId(family, "power", groupTier)];
                for (var groups = 0; groups <= family.MaxCount("power") - count; groups++)
                    Visit(groupTier + 1, count + groups, watts + (long)groups * PsuWatts(groupTier), checked(value + groups * price));
            }
            Visit(1, 0, 0, 0); return maximum;
        }
        if (family.Key == "ram")
        {
            long maximum = 0;
            var count = family.MaxCount("memory");
            var body = prices["pcrepair.ram_body"];
            for (var four = 0; four <= count; four++)
            for (var eight = 0; eight + four <= count; eight++)
            for (var sixteen = 0; sixteen + eight + four <= count; sixteen++)
            {
                var capacity = four * 4 + eight * 8 + sixteen * 16;
                if (capacity > 0 && RamTier(capacity) == tier)
                    maximum = Math.Max(maximum, checked(body + four * prices["pcrepair.ram_memory_4gb"] +
                        eight * prices["pcrepair.ram_memory_8gb"] + sixteen * prices["pcrepair.ram_memory_16gb"]));
            }
            return maximum;
        }
        return family.Kinds.Sum(kind => checked(Definitions.Where(definition => definition.Family == family && definition.Kind == kind &&
            (!family.PerformanceKind(kind) || definition.Tier == tier)).Max(definition => prices[definition.Identifier]) * family.MaxCount(kind)));
    }
}
