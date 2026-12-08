using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

/// <summary>硬件基础价值的唯一价格表；市场、议价、整机加价与实际组成另行处理。</summary>
internal static class HardwareEconomyPrices
{
    private static readonly Dictionary<string, long> Parts = ComponentRecipes.Definitions.ToDictionary(
        part => part.Identifier, part => ComponentCatalog.ForCore(part.Identifier)?.Gpu?.CoreValue ??
            ProductionCatalog.Find(part.Identifier).PerfectValue, StringComparer.Ordinal);
    private static readonly Dictionary<string, long[]> Components = BuildComponents();
    private static readonly long[] MiningBodies = { 80, 225, 540, 1000, 1600 };
    private static readonly long[] ServerBodies = { 140, 180, 530, 1040, 2000 };
    private static readonly long[] UnopenedCrates = { 550, 800, 1250, 2000, 2800 };

    private static int Index(int tier) => Math.Clamp(tier, 1, 5) - 1;
    internal static long Component(string stem, int tier) => Components.TryGetValue(stem, out var values)
        ? values[Index(tier)] : throw new ArgumentOutOfRangeException(nameof(stem), stem, "未知硬件价格类别。");
    internal static long Part(string identifier) => Parts.TryGetValue(identifier, out var value)
        ? value : throw new ArgumentOutOfRangeException(nameof(identifier), identifier, "未知子件价格规格。");
    internal static long DedicatedBody(string kind, int tier) => kind switch
    {
        "mining" => MiningBodies[Index(tier)],
        "server" => ServerBodies[Index(tier)],
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "未知专用机箱价格类别。")
    };
    internal static long UnopenedCrate(int tier) => UnopenedCrates[Index(tier)];

    private static Dictionary<string, long[]> BuildComponents()
    {
        var result = new Dictionary<string, long[]>(StringComparer.Ordinal);
        foreach (var family in ComponentRecipes.All)
            result.Add(family.Stem, Enumerable.Range(1, 5)
                .Select(tier => ComponentRecipes.StandardWholeValue(family, tier, Parts)).ToArray());
        foreach (var stem in new[] { "computer_case", "component_cpu", "component_motherboard" })
            result.Add(stem, Enumerable.Range(1, 5)
                .Select(tier => ProductionCatalog.Find("pcrepair." + stem + "_t" + tier).PerfectValue).ToArray());
        return result;
    }
}
