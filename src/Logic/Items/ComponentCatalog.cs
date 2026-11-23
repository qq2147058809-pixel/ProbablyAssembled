using System;
using System.Collections.Generic;

namespace PCExpansion;

// Stable whole-component identities, physical sizes and base prices.
// Native initialization and translated text are owned by Mod/Items.
internal static class ComponentCatalog
{
    // 类型标签：插槽过滤与物品识别用
    internal const string CaseTag = "PCREPAIR_CASE";
    internal const string PsuTag = "PCREPAIR_PSU";
    internal const string MotherboardTag = "PCREPAIR_MOTHERBOARD";
    internal const string HddTag = "PCREPAIR_HDD";
    internal const string RamTag = "PCREPAIR_RAM";
    internal const string GpuTag = "PCREPAIR_GPU";
    internal const string FanTag = "PCREPAIR_FAN";
    internal const string CpuTag = "PCREPAIR_CPU";
    internal const string CoolerTag = "PCREPAIR_COOLER";
    internal const string MarkerTag = "PCREPAIR_COMPONENT";

    // 分级与状态标签
    internal static readonly string[] TierTags =
    {
        "PCREPAIR_T1", "PCREPAIR_T2", "PCREPAIR_T3", "PCREPAIR_T4", "PCREPAIR_T5"
    };
    internal const string BrokenTag = "PCREPAIR_BROKEN";

    internal const int TierCount = 5;

    /// <summary>一种配件类型（机箱或某类配件）的静态定义。</summary>
    internal sealed class Type
    {
        internal readonly string Stem;
        internal readonly string Tag;
        internal string NameKey => "item.type." + Stem + ".name";

        internal readonly string[] TierModels;
        internal readonly int Width, Height;
        internal readonly bool IsCase;

        internal Type(string stem, string tag,
            int width, int height, bool isCase, params string[] tierModels)
        {
            Stem = stem;
            Tag = tag;
            if (tierModels.Length != TierCount)
                throw new ArgumentException("每种配件必须配置 T1 至 T5 五个型号。", nameof(tierModels));
            TierModels = tierModels;
            Width = width;
            Height = height;
            IsCase = isCase;
        }
    }

    internal static readonly Type[] All =
    {
        new("computer_case", CaseTag, 4, 4, true,
            "MATREXX 30", "NZXT H5", "Corsair 4000D", "Lian Li O11 EVO", "Corsair 1000D"),
        new("component_psu", PsuTag, 2, 2, false,
            "MWE 450", "Corsair CX650", "Seasonic GX-750", "Corsair RM850x", "Dark Power 13"),
        new("component_motherboard", MotherboardTag, 4, 4, false,
            "MSI H610M-G", "ASUS TUF B760", "MSI Z790 Tomahawk", "A-SUS R0G Z790-E", "ASUS R0G Z890 Hero"),
        new("component_hdd", HddTag, 3, 1, false,
            "SSD-1 256GB", "SSD-2 512GB", "SSD-3 1TB", "SSD-4 2TB", "SSD-5 4TB"),
        new("component_ram", RamTag, 1, 3, false,
            "Kingston Beast 8GB", "Corsair Vengeance 16GB", "Kingston Renegade 32GB",
            "G.SKILL Trident Z5 48GB", "Corsair Dominator 64GB"),
        new("component_gpu", GpuTag, 2, 4, false,
            "rux 3050", "rux 4060", "rux 4070", "rux 4080 SUPER", "rux 5090"),
        new("component_fan", FanTag, 2, 2, false,
            "ARCTIC P12", "CM Mobius 120", "be quiet! Silent Wings 4", "Noctua A12x25", "Corsair QX120"),
        new("component_cpu", CpuTag, 2, 2, false,
            "Core i3-10100F", "Core i5-12400F", "Core i7-13700K", "Core i9-14900K", "Core Ultra 9 285K"),
        new("component_cooler", CoolerTag, 2, 2, false,
            "DeepCool AG400", "Thermalright PA120 SE", "Noctua NH-D15", "NZXT Kraken 360", "Corsair TITAN 360 LCD"),
    };

    /// <summary>一种具体物品：类型 × 等级 × 完好/损坏。</summary>
    internal sealed class Item
    {
        internal readonly Type Owner;
        internal readonly int Tier;
        internal readonly bool Broken;

        internal Item(Type owner, int tier, bool broken)
        {
            Owner = owner;
            Tier = tier;
            Broken = broken;
        }

        internal string Id => "pcrepair." + Owner.Stem + "_t" + Tier + (Broken ? "_broken" : "");
        internal string SpriteKey => Id;
        // 完整件使用统一价格表；破损件按完好价 20% 回收。
        internal long Value
        {
            get => ComponentCatalog.ValueFor(Owner, Tier, Broken);
        }
    }

    private static Dictionary<string, Item>? _itemsById;
    private static readonly IReadOnlyList<Item> Definitions = CreateDefinitions();

    internal static IEnumerable<Item> AllItems() => Definitions;

    private static IReadOnlyList<Item> CreateDefinitions()
    {
        var items = new List<Item>();
        foreach (var t in All)
            for (var tier = 1; tier <= TierCount; tier++)
            {
                items.Add(new Item(t, tier, false));
                items.Add(new Item(t, tier, true));
            }
        return items.AsReadOnly();
    }

    internal static Item? Find(string? id)
    {
        if (_itemsById == null)
        {
            _itemsById = new Dictionary<string, Item>();
            foreach (var item in AllItems()) _itemsById[item.Id] = item;
        }
        return _itemsById.TryGetValue((id ?? "").Replace("\0", "").Trim(), out var found) ? found : null;
    }

    internal static long ValueFor(Type type, int tier, bool broken)
    {
        var intact = HardwareEconomyPrices.Component(type.Stem, tier);
        return broken ? Math.Max(1, (long)Math.Round(intact * 0.20)) : intact;
    }

    internal static bool IsHighEndEligible(Item spec) =>
        spec.Tier >= 5 || (spec.Tier == 4 &&
            (spec.Owner.Tag == GpuTag || spec.Owner.Tag == CpuTag));

    internal static bool IsHighContrabandEligible(Item spec) =>
        spec.Tier == 5 && (spec.Owner.Tag == CpuTag || spec.Owner.Tag == GpuTag);

    internal static bool IsDedicatedMachine(string? identifier)
    {
        if (identifier == null) return false;
        for (var tier = 1; tier <= 5; tier++)
            if (identifier == "pcrepair.mining_case_t" + tier || identifier == "pcrepair.server_case_t" + tier) return true;
        return CollectionHardwareProfiles.IsDoctorBody(identifier);
    }
}
