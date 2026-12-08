using System;
using System.Collections.Generic;
using System.Linq;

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
            // Historical IDs cover exactly five tiers; additional models are registered separately.
            if (tierModels.Length != TierCount)
                throw new ArgumentException("每种配件必须配置 T1 至 T5 五个原有型号。", nameof(tierModels));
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

    internal sealed class GpuProfile
    {
        internal readonly string CoreId;
        internal readonly string? CoreAssetName;
        internal readonly int ModuleCount, MemoryModuleGB;
        internal int StandardMemoryGB => ModuleCount * MemoryModuleGB;
        internal readonly long CoreValue;
        internal readonly double GraphicsFactor;
        internal readonly decimal CoreHash, MemoryHash, LargeHash;

        internal GpuProfile(string coreId, int modules, int moduleGB, long coreValue,
            double graphics, decimal coreHash, decimal memoryHash, decimal largeHash, string? coreAssetName = null)
        {
            CoreId = coreId;
            CoreAssetName = coreAssetName;
            ModuleCount = modules;
            MemoryModuleGB = moduleGB;
            CoreValue = coreValue;
            GraphicsFactor = graphics;
            CoreHash = coreHash;
            MemoryHash = memoryHash;
            LargeHash = largeHash;
        }
    }

    internal sealed record PlatformPart(string Key, string Name, int Tier, long Price, long DiePrice = 0,
        int GameIndex = 100, int RenderIndex = 100, int Load = 0)
    {
        internal bool IsCpu => DiePrice > 0;
        internal string DieId => "pcrepair.unlidded_cpu_amd_" + Key;
    }

    internal sealed class Model
    {
        internal readonly Type Owner;
        internal readonly int Tier, SupplyWeight;
        internal readonly PlatformPart? Platform;
        internal readonly string Name, IntactId, AssetName;
        internal readonly bool IsLegacy;
        internal readonly string? TextKeyPrefix;
        internal readonly GpuProfile? Gpu;
        private readonly long? standardValue;

        internal Model(Type owner, int tier, string name, string intactId, string assetName,
            bool isLegacy, int supplyWeight, GpuProfile? gpu = null, long? standardValue = null, string? textKeyPrefix = null, PlatformPart? platform = null)
        {
            Owner = owner;
            Tier = tier;
            Name = name;
            IntactId = intactId;
            AssetName = assetName;
            IsLegacy = isLegacy;
            SupplyWeight = supplyWeight;
            Platform = platform;
            Gpu = gpu;
            this.standardValue = standardValue;
            TextKeyPrefix = textKeyPrefix;
        }

        internal string Identifier(bool broken) => broken ? IntactId + "_broken" : IntactId;
        internal long Value(bool broken)
        {
            var intact = standardValue ?? HardwareEconomyPrices.Component(Owner.Stem, Tier);
            return broken ? Math.Max(1, (long)Math.Round(intact * .20)) : intact;
        }
    }

    internal sealed class Item
    {
        internal readonly Model Model;
        internal readonly Type Owner;
        internal readonly int Tier;
        internal readonly bool Broken;

        internal Item(Model model, bool broken)
        {
            Model = model;
            Owner = model.Owner;
            Tier = model.Tier;
            Broken = broken;
        }

        // Fixed historical rewards and fixtures explicitly request the original model.
        internal Item(Type owner, int tier, bool broken) : this(LegacyModel(owner, tier), broken) { }
        internal string Id => Model.Identifier(Broken);
        internal string SpriteKey => Id;
        internal long Value => Model.Value(Broken);
    }

    private static readonly GpuProfile[] LegacyGpu =
    {
        new("pcrepair.gpu_core_t1", 2, 4, 120, 1, 10, 14, 14),
        new("pcrepair.gpu_core_t2", 2, 4, 316, 1, 16, 20, 23),
        new("pcrepair.gpu_core_t3", 3, 4, 677, 1, 25, 27, 36),
        new("pcrepair.gpu_core_t4", 4, 4, 1038, 1, 39, 36, 60),
        new("pcrepair.gpu_core_t5", 4, 8, 1309, 1, 60, 48, 95)
    };

    private static IReadOnlyList<Model> CreateModels()
    {
        var models = new List<Model>();
        foreach (var type in All)
        {
            for (var tier = 1; tier <= type.TierModels.Length; tier++)
            {
                var asset = type.Stem + "_t" + tier;
                var gpu = type.Tag == GpuTag ? LegacyGpu[tier - 1] : null;
                models.Add(new Model(type, tier, type.TierModels[tier - 1], "pcrepair." + asset, asset,
                    true, gpu != null && tier == 4 ? 2 : 1, gpu));
            }
        }

        var graphics = Array.Find(All, type => type.Tag == GpuTag)!;
        void Radeon(string key, int tier, string name, int modules, int moduleGB, long coreValue,
            long cardValue, double graphicsFactor, decimal coreHash, decimal memoryHash, decimal largeHash)
        {
            var gpu = new GpuProfile("pcrepair.gpu_core_" + key, modules, moduleGB,
                coreValue, graphicsFactor, coreHash, memoryHash, largeHash, "core_" + key);
            models.Add(new Model(graphics, tier, "dma " + name, "pcrepair.component_gpu_" + key,
                "gpu_" + key, false, 1, gpu, cardValue, "item.radeon."));
        }
        Radeon("rx580", 1, "RX 580", 2, 4, 80, 180, .72, 8, 15, 14);
        Radeon("rx5700xt", 2, "RX 5700 XT", 2, 4, 250, 350, .88, 14, 23, 24);
        Radeon("rx6800xt", 3, "RX 6800 XT", 4, 4, 720, 880, 1, 23, 29, 39);
        Radeon("rx9070xt", 4, "RX 9070 XT", 2, 8, 840, 1000, .95, 36, 38, 62);
        Radeon("rx7900xtx", 4, "RX 7900 XTX", 3, 8, 1170, 1390, 1, 38, 40, 66);
        return models.AsReadOnly();
    }

    internal sealed class Index
    {
        internal readonly IReadOnlyList<Model> Models;
        internal readonly IReadOnlyList<Item> Items;
        internal readonly Dictionary<string, Item> ById;
        internal readonly Dictionary<(Type, int), IReadOnlyList<Model>> ByTier;

        internal Index(IReadOnlyList<Model> models)
        {
            Models = models;
            Items = Array.AsReadOnly(models.SelectMany(model => new[] { new Item(model, false), new Item(model, true) }).ToArray());
            ById = Items.ToDictionary(item => item.Id, StringComparer.Ordinal);
            ByTier = GroupModels(models);
        }
    }

    internal static readonly Index BuiltIn = new(CreateModels());
    private static Index current = BuiltIn;
    internal static IReadOnlyList<Model> Models = BuiltIn.Models;
    internal static bool AmdEnabled => current != BuiltIn;
    internal static bool Compatible(Model board, Model cpu) => (board.Platform == null) == (cpu.Platform == null);

    internal static Dictionary<(Type, int), IReadOnlyList<Model>> GroupModels(IEnumerable<Model> models) => models
        .GroupBy(model => (model.Owner, model.Tier))
        .ToDictionary(group => group.Key, group => (IReadOnlyList<Model>)Array.AsReadOnly(group.ToArray()));
    private static readonly Dictionary<string, Model> ByCore = BuiltIn.Models.Where(model => model.Gpu != null)
        .SelectMany(model => new[] { (model.Gpu!.CoreId, model), (model.Gpu.CoreId + "_broken", model) })
        .ToDictionary(pair => pair.Item1, pair => pair.model, StringComparer.Ordinal);

    internal static void Use(Index index)
    {
        current = index;
        Models = index.Models;
    }

    internal static Index CreatePlatform(IReadOnlyList<PlatformPart> parts)
    {
        var board = Array.Find(All, type => type.Tag == MotherboardTag)!;
        var cpu = Array.Find(All, type => type.Tag == CpuTag)!;
        var models = new List<Model>(BuiltIn.Models);
        if (parts.Count != 0)
        {
            var index = models.FindIndex(model => model.Owner == cpu && model.Tier == 4);
            var intel = models[index];
            models[index] = new Model(cpu, 4, intel.Name, intel.IntactId, intel.AssetName, true, 2);
        }
        foreach (var part in parts)
        {
            var type = part.IsCpu ? cpu : board;
            var asset = type.Stem + "_amd_" + part.Key;
            models.Add(new Model(type, part.Tier, part.Name, "pcrepair." + asset, asset,
                false, 1, standardValue: part.Price, textKeyPrefix: "item.amd.", platform: part));
        }
        return new Index(models.AsReadOnly());
    }

    internal static IEnumerable<Item> AllItems() => current.Items;
    internal static IReadOnlyList<Model> ModelsFor(Type type, int tier) => current.ByTier[(type, tier)];
    // The caller supplies a zero-based roll. Single-model slots retain their original RNG sequence.
    internal static Model PickModel(Type type, int tier, Func<int, int> nextExclusive)
    {
        var candidates = ModelsFor(type, tier);
        if (candidates.Count == 1) return candidates[0];
        var roll = nextExclusive(candidates.Sum(candidate => candidate.SupplyWeight));
        for (var index = 0; index < candidates.Count - 1; index++)
        {
            var candidate = candidates[index];
            if (roll < candidate.SupplyWeight) return candidate;
            roll -= candidate.SupplyWeight;
        }
        return candidates[candidates.Count - 1];
    }

    internal static Model LegacyModel(Type type, int tier) => ModelsFor(type, tier).First(model => model.IsLegacy);
    internal static Model? ForCore(string id) => ByCore.TryGetValue(id, out var model) ? model : null;
    internal static Item? Find(string? id) =>
        current.ById.TryGetValue((id ?? "").Replace("\0", "").Trim(), out var item) ? item : null;

    // A saved slot or reservation can refer to a published model even without its addon.
    internal const string AmdCpuPrefix = "pcrepair.component_cpu_amd_", AmdBoardPrefix = "pcrepair.component_motherboard_amd_",
        AmdDiePrefix = "pcrepair.unlidded_cpu_amd_";
    internal static (Type Owner, int Tier)? FindSaved(string id)
    {
        if (Find(id) is { } active)
        {
            if (active.Model.Platform != null && active.Id != id) return null;
            return (active.Owner, active.Tier);
        }
        if (AmdEnabled) return null;
        if (id.EndsWith("_broken", StringComparison.Ordinal)) id = id.Substring(0, id.Length - 7);
        if (id.StartsWith(AmdCpuPrefix, StringComparison.Ordinal) &&
            ProductionCatalog.SavedSupplyLimits(AmdDiePrefix + id.Substring(AmdCpuPrefix.Length))?.Cpu is { } cpu)
            return (cpu.Owner, cpu.Tier);
        if (id.StartsWith(AmdBoardPrefix, StringComparison.Ordinal))
        {
            var tier = id.Substring(AmdBoardPrefix.Length) switch
            {
                "b450m_mortar_max" => 1, "b650m_aorus_elite_ax" => 2, "tuf_b550m_plus_wifi" => 3,
                "rog_strix_b650_a_gaming_wifi" => 4, "x870e_taichi" => 5, _ => 0
            };
            if (tier != 0) return (Array.Find(All, type => type.Tag == MotherboardTag)!, tier);
        }
        return null;
    }

    internal static long ValueFor(Type type, int tier, bool broken) => LegacyModel(type, tier).Value(broken);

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
        return identifier == ServerRoomMachineCatalog.DoctorProduction || CollectionHardwareProfiles.IsDoctorBody(identifier);
    }
}
