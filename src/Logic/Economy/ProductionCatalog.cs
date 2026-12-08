using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace PCExpansion;

internal enum ProductionMachine { CaseFormer, PartsMill, ChipPackager }
internal enum ProductionSupplyChannel { Materials, Dies }

internal sealed class ProductionSupply
{
    internal readonly string ItemId;
    internal readonly ComponentCatalog.Model? Cpu;
    internal readonly ProductionSupplyChannel Channel;
    internal readonly long UnitPrice;
    internal readonly int MaximumQuantity, OpeningDay, ReorderDays;
    internal ProductionSupply(string id, ProductionSupplyChannel channel, long price, int maximum, int openingDay, int reorderDays, ComponentCatalog.Model? cpu = null)
    { Cpu = cpu; ItemId = id; Channel = channel; UnitPrice = price; MaximumQuantity = maximum; OpeningDay = openingDay; ReorderDays = reorderDays; }
}

internal sealed class ProductionRecipe
{
    internal readonly string OutputId, BlueprintId;
    internal readonly ProductionMachine Machine;
    internal readonly int Difficulty, WorkPoints, BatchLimit, BaseYieldPercent, MetalPoints;
    internal readonly long PerfectValue, BlueprintPrice, ProcessFee;
    internal readonly IReadOnlyDictionary<string, int> Materials;
    private readonly ComponentCatalog.Type? wholeType;
    internal ProductionRecipe(string output, ProductionMachine machine, int difficulty, long value, long blueprintPrice, long fee,
        int workPoints, int batchLimit, int yieldPercent, int metalPoints, params (string Id, int Count)[] materials)
    {
        OutputId = output; Machine = machine; Difficulty = difficulty; PerfectValue = value; BlueprintPrice = blueprintPrice; ProcessFee = fee;
        WorkPoints = workPoints; BatchLimit = batchLimit; BaseYieldPercent = yieldPercent; MetalPoints = metalPoints;
        var model = ComponentCatalog.Find(output)?.Model;
        wholeType = model?.Owner;
        var graphics = ComponentCatalog.ForCore(output);
        BlueprintId = graphics != null ? ComponentCatalog.LegacyModel(graphics.Owner, graphics.Tier).Gpu!.CoreId :
            model?.Platform != null ? ComponentCatalog.LegacyModel(model.Owner, model.Tier).IntactId : output;
        Materials = new ReadOnlyDictionary<string, int>(materials.ToDictionary(x => x.Id, x => x.Count, StringComparer.Ordinal));
    }
    internal string OutputFor(bool good) => good ? OutputId : OutputId + "_broken";
    internal bool IsCpu => wholeType?.Tag == ComponentCatalog.CpuTag;
    internal bool IsInternalPart => wholeType == null;
    internal bool CanScan => IsInternalPart || IsCpu;
    internal int BlueprintOpeningDay => ProductionCatalog.BlueprintOpeningDay(Difficulty);
    internal long ScanFee => (BlueprintPrice + 3) / 4;
    internal int ScanWorkPoints => Difficulty switch { 1 => 50, 2 => 80, 3 => 110, 4 => 150, _ => 200 };
    internal int BrokenScanQuality => Difficulty switch { 1 => 16, 2 => 24, 3 => 40, 4 => 56, _ => 72 };
    // Cost preview uses normal-purity ingots; physical points belong to the machine's separate balance.
    internal long InputCost => Materials.Sum(x => (x.Key == "scrap_metal" ? 10 : ProductionCatalog.Supply(x.Key).UnitPrice) * x.Value) + (MetalPoints + 1L) / 2;
    internal long UnitCost => InputCost + ProcessFee;
}

/// <summary>Approved manufacturing whitelist; whole assemblies and dedicated cases are absent.</summary>
internal static class ProductionCatalog
{
    internal const string GpuDie = "pcrepair.gpu_die", SsdControllerDie = "pcrepair.ssd_controller_die", MemoryDie = "pcrepair.memory_die";
    internal static string UnliddedCpu(int tier) => "pcrepair.unlidded_cpu_t" + tier;
    // The optional test bridge supplies a predicate bound to its marked new game.
    internal static Func<bool>? TestSaveActive { private get; set; }
    internal static int AccessDay(int normalDay) =>
        TestSaveActive?.Invoke() == true ? Math.Min(1, normalDay) : normalDay;
    internal static int OpeningDay(int difficulty) => AccessDay(difficulty switch { 1 => 6, 2 => 9, 3 => 15, 4 => 22, _ => 30 });
    internal static int BlueprintOpeningDay(int difficulty) => AccessDay(difficulty switch { 1 => 6, 2 => 12, 3 => 24, 4 => 40, _ => 55 });
    private static IReadOnlyList<ProductionSupply> BaseSupplies() => Array.AsReadOnly(new[]
    {
        new ProductionSupply("common_electronic", ProductionSupplyChannel.Materials, 33, 48, 0, 5),
        new ProductionSupply("wire", ProductionSupplyChannel.Materials, 16, 64, 0, 5),
        new ProductionSupply("printer_plastic", ProductionSupplyChannel.Materials, 12, 72, 0, 5),
        new ProductionSupply("nuts_metal", ProductionSupplyChannel.Materials, 14, 64, 0, 5),
        new ProductionSupply("metal_ingot", ProductionSupplyChannel.Materials, 50, 24, 0, 5),
        new ProductionSupply("scrap_metal", ProductionSupplyChannel.Materials, 10, 16, ProductionSupplyRules.BasketOpeningDay, 0),
        new ProductionSupply(GpuDie, ProductionSupplyChannel.Dies, 36, 12, 6, 4),
        new ProductionSupply(SsdControllerDie, ProductionSupplyChannel.Dies, 16, 12, 6, 4),
        new ProductionSupply(MemoryDie, ProductionSupplyChannel.Dies, 9, 40, 6, 4),
        new ProductionSupply(UnliddedCpu(1), ProductionSupplyChannel.Dies, 85, 10, 6, 4, ComponentCatalog.Find("pcrepair.component_cpu_t1")!.Model),
        new ProductionSupply(UnliddedCpu(2), ProductionSupplyChannel.Dies, 150, 9, 9, 4, ComponentCatalog.Find("pcrepair.component_cpu_t2")!.Model),
        new ProductionSupply(UnliddedCpu(3), ProductionSupplyChannel.Dies, 255, 8, 15, 4, ComponentCatalog.Find("pcrepair.component_cpu_t3")!.Model),
        new ProductionSupply(UnliddedCpu(4), ProductionSupplyChannel.Dies, 440, 6, 22, 4, ComponentCatalog.Find("pcrepair.component_cpu_t4")!.Model),
        new ProductionSupply(UnliddedCpu(5), ProductionSupplyChannel.Dies, 730, 5, 30, 4, ComponentCatalog.Find("pcrepair.component_cpu_t5")!.Model)
    });
    internal sealed class Index
    {
        internal readonly IReadOnlyList<ProductionSupply> Supplies;
        internal readonly IReadOnlyList<ProductionRecipe> Recipes, Blueprints;
        internal readonly Dictionary<string, ProductionSupply> SuppliesById;
        internal readonly Dictionary<string, ProductionRecipe> RecipesById;

        internal Index(IReadOnlyList<ProductionSupply> supplies, IReadOnlyList<ProductionRecipe> recipes)
        {
            Supplies = supplies;
            Recipes = recipes;
            Blueprints = Array.AsReadOnly(recipes.Where(recipe => recipe.BlueprintId == recipe.OutputId).ToArray());
            SuppliesById = supplies.ToDictionary(supply => supply.ItemId, StringComparer.Ordinal);
            RecipesById = recipes.ToDictionary(recipe => recipe.OutputId, StringComparer.Ordinal);
        }
    }

    internal static readonly Index BuiltIn = new(BaseSupplies(), BuildRecipes(ComponentCatalog.BuiltIn.Models));
    private static Index current = BuiltIn;
    internal static IReadOnlyList<ProductionSupply> Supplies = BuiltIn.Supplies;
    internal static IReadOnlyList<ProductionRecipe> Recipes = BuiltIn.Recipes, Blueprints = BuiltIn.Blueprints;
    internal static bool IsDieSupply(string id) => current.SuppliesById.TryGetValue(id, out var supply) && supply.Channel == ProductionSupplyChannel.Dies;
    internal static ComponentCatalog.Model? CpuForDie(string id) => current.SuppliesById.TryGetValue(id, out var supply) ? supply.Cpu : null;
    internal static ProductionSupply Supply(string id) => current.SuppliesById[id];
    internal static bool SupplyAvailable(string id) => current.SuppliesById.ContainsKey(id);

    // Save admission needs the published tier limits even on a cold start without
    // the addon. These six historical identities never enter the purchasable catalog.
    private static readonly Dictionary<string, int> savedAmdDieTiers = new(StringComparer.Ordinal)
    {
        ["pcrepair.unlidded_cpu_amd_r5_3600"] = 1, ["pcrepair.unlidded_cpu_amd_r5_7500f"] = 2,
        ["pcrepair.unlidded_cpu_amd_r7_5800x3d"] = 3, ["pcrepair.unlidded_cpu_amd_r7_7800x3d"] = 4,
        ["pcrepair.unlidded_cpu_amd_r9_7950x"] = 4, ["pcrepair.unlidded_cpu_amd_r9_9950x3d"] = 5
    };
    internal static int SavedSupplyCount => Math.Max(Supplies.Count, BuiltIn.Supplies.Count + savedAmdDieTiers.Count);
    internal static ProductionSupply? SavedSupplyLimits(string id) => current.SuppliesById.TryGetValue(id, out var supply) ? supply :
        savedAmdDieTiers.TryGetValue(id, out var tier) ? BuiltIn.SuppliesById[UnliddedCpu(tier)] : null;
    internal static ProductionRecipe Find(string outputId) => current.RecipesById[outputId];
    internal static bool TryFind(string outputId, out ProductionRecipe recipe) => current.RecipesById.TryGetValue(outputId, out recipe!);

    internal static void Use(Index index)
    {
        current = index;
        Supplies = index.Supplies;
        Recipes = index.Recipes;
        Blueprints = index.Blueprints;
    }

    internal static Index CreatePlatform()
    {
        var supplies = new List<ProductionSupply>(BaseSupplies());
        foreach (var model in ComponentCatalog.Models.Where(model => model.Platform?.IsCpu == true))
        {
            var part = model.Platform!;
            var original = BuiltIn.SuppliesById[UnliddedCpu(model.Tier)];
            supplies.Add(new ProductionSupply(part.DieId, original.Channel, part.DiePrice, original.MaximumQuantity,
                original.OpeningDay, original.ReorderDays, model));
        }
        return new Index(supplies.AsReadOnly(), BuildRecipes(ComponentCatalog.Models));
    }

    private static IReadOnlyList<ProductionRecipe> BuildRecipes(IReadOnlyList<ComponentCatalog.Model> models)
    {
        var result = new List<ProductionRecipe>();
        void Add(string id, ProductionMachine machine, int difficulty, long price, long blueprintPrice, long fee, int work, int limit, int yield,
            int points, params (string Id, int Count)[] inputs) => result.Add(new ProductionRecipe("pcrepair." + id,
                machine, difficulty, price, blueprintPrice, fee, work, limit, yield, points, inputs));
        const ProductionMachine parts = ProductionMachine.PartsMill, chip = ProductionMachine.ChipPackager, shell = ProductionMachine.CaseFormer;
        const string wire = "wire", nut = "nuts_metal", plastic = "printer_plastic", electronic = "common_electronic";
        Add("gpu_body", shell, 1, 40, 60, 0, 7, 12, 90, 29, (wire, 1));
        Add("ram_body", shell, 1, 20, 60, 0, 4, 24, 90, 30);
        Add("ssd_body", shell, 1, 30, 60, 0, 2, 24, 90, 22, (plastic, 1));
        Add("psu_body", shell, 1, 15, 60, 0, 4, 24, 90, 22);
        Add("fan_body", shell, 1, 20, 60, 0, 4, 24, 90, 6, (plastic, 1));
        Add("cooler_body", shell, 1, 30, 60, 0, 7, 12, 90, 44);
        Add("gpu_memory_4gb", chip, 1, 30, 60, 1, 2, 24, 90, 0, (MemoryDie, 1), (plastic, 1));
        Add("gpu_memory_8gb", chip, 3, 60, 90, 13, 4, 24, 86, 0, (MemoryDie, 2), (wire, 1));
        Add("ram_memory_4gb", chip, 1, 80, 120, 4, 2, 24, 90, 0, (MemoryDie, 1), ("metal_ingot", 1));
        Add("ram_memory_8gb", chip, 2, 160, 240, 0, 4, 24, 88, 0, (MemoryDie, 2), (plastic, 1), (electronic, 3));
        Add("ram_memory_16gb", chip, 3, 320, 480, 6, 6, 8, 86, 0, (MemoryDie, 4), (wire, 1), (electronic, 6));
        Add("ssd_flash_256gb", chip, 1, 15, 60, 1, 2, 24, 90, 0, (MemoryDie, 1));
        Add("ssd_flash_512gb", chip, 2, 30, 60, 4, 3, 24, 88, 0, (MemoryDie, 2));
        Add("ssd_flash_1024gb", chip, 3, 60, 90, 4, 5, 8, 86, 0, (MemoryDie, 3), (plastic, 1));
        Add("cooler_fan_standard", parts, 1, 20, 60, 2, 3, 24, 90, 0, (plastic, 1));
        Add("cooler_fan_enhanced", parts, 3, 40, 60, 5, 4, 24, 87, 0, (plastic, 1), (nut, 1));
        Add("gpu_core_t1", chip, 1, 120, 180, 7, 10, 8, 90, 0, (GpuDie, 1), (wire, 1), (electronic, 1));
        Add("gpu_core_t2", chip, 2, 316, 480, 18, 14, 6, 88, 0, (GpuDie, 1), (wire, 2), (electronic, 5));
        Add("gpu_core_t3", chip, 3, 677, 1020, 30, 20, 4, 86, 0, (GpuDie, 1), (wire, 3), (electronic, 13));
        Add("gpu_core_t4", chip, 4, 1038, 1560, 9, 25, 3, 83, 0, (GpuDie, 1), (wire, 4), (electronic, 22));
        Add("gpu_core_t5", chip, 5, 1309, 1970, 1410, 50, 2, 80, 0, (GpuDie, 1), (wire, 5), (electronic, 28));
        void AddRadeon(string id, int cables, int electronics)
        {
            var model = ComponentCatalog.ForCore("pcrepair." + id)!;
            var blueprintId = ComponentCatalog.LegacyModel(model.Owner, model.Tier).Gpu!.CoreId;
            var blueprint = result.First(recipe => recipe.OutputId == blueprintId);
            var inputs = new List<(string Id, int Count)> { (GpuDie, 1), (wire, cables) };
            if (electronics > 0) inputs.Add((electronic, electronics));
            Add(id, chip, model.Tier, model.Gpu!.CoreValue, blueprint.BlueprintPrice, blueprint.ProcessFee,
                blueprint.WorkPoints, blueprint.BatchLimit, blueprint.BaseYieldPercent, 0, inputs.ToArray());
        }
        AddRadeon("gpu_core_rx580", 1, 0);
        AddRadeon("gpu_core_rx5700xt", 2, 3);
        AddRadeon("gpu_core_rx6800xt", 3, 14);
        AddRadeon("gpu_core_rx9070xt", 4, 17);
        AddRadeon("gpu_core_rx7900xtx", 4, 25);
        Add("ssd_controller_t1", chip, 1, 95, 150, 9, 3, 24, 90, 0, (SsdControllerDie, 1), ("metal_ingot", 1));
        Add("ssd_controller_t2", chip, 2, 204, 310, 12, 7, 8, 88, 0, (SsdControllerDie, 1), ("metal_ingot", 2), (electronic, 1));
        Add("ssd_controller_t3", chip, 3, 423, 640, 7, 10, 6, 86, 0, (SsdControllerDie, 1), ("metal_ingot", 3), (electronic, 5));
        Add("ssd_controller_t4", chip, 4, 612, 920, 9, 14, 4, 83, 0, (SsdControllerDie, 1), ("metal_ingot", 4), (electronic, 8));
        Add("ssd_controller_t5", chip, 5, 741, 1120, 32, 20, 4, 80, 0, (SsdControllerDie, 1), ("metal_ingot", 5), (electronic, 9));
        Add("psu_power_t1", parts, 1, 120, 180, 11, 11, 8, 90, 0, (electronic, 2), (wire, 1));
        Add("psu_power_t2", parts, 2, 240, 360, 9, 14, 6, 88, 0, (electronic, 5), (wire, 1));
        Add("psu_power_t3", parts, 3, 480, 720, 6, 20, 4, 87, 0, (electronic, 10), (wire, 3));
        Add("psu_power_t4", parts, 4, 720, 1080, 13, 50, 4, 86, 0, (electronic, 15), (wire, 4));
        Add("psu_power_t5", parts, 5, 1200, 1800, 21, 50, 3, 85, 0, (electronic, 26), (wire, 5));
        Add("fan_rotor_t1", parts, 1, 30, 60, 7, 4, 24, 90, 0, (wire, 1));
        Add("fan_rotor_t2", parts, 2, 74, 120, 31, 5, 12, 88, 20, (wire, 1));
        Add("fan_rotor_t3", parts, 3, 163, 250, 21, 7, 8, 87, 20, (wire, 2), (electronic, 2));
        Add("fan_rotor_t4", parts, 4, 252, 380, 7, 7, 6, 86, 60, (wire, 4), (electronic, 3));
        Add("fan_rotor_t5", parts, 5, 341, 520, 15, 20, 6, 85, 80, (wire, 5), (electronic, 4));
        Add("cooler_thermal_t1", parts, 1, 50, 80, 15, 4, 24, 90, 20, (nut, 1));
        Add("cooler_thermal_t2", parts, 2, 139, 210, 9, 7, 8, 88, 40, (nut, 1), (electronic, 2));
        Add("cooler_thermal_t3", parts, 3, 317, 480, 18, 10, 8, 87, 60, (nut, 3), (electronic, 5));
        Add("cooler_thermal_t4", parts, 4, 474, 720, 16, 20, 6, 86, 80, (nut, 4), (electronic, 8));
        Add("cooler_thermal_t5", parts, 5, 652, 980, 9, 25, 4, 85, 100, (nut, 5), (electronic, 12));
        Add("component_cpu_t1", chip, 1, 180, 240, 5, 16, 6, 90, 0, (UnliddedCpu(1), 1), (wire, 1), (electronic, 1));
        Add("component_cpu_t2", chip, 2, 340, 400, 18, 25, 4, 88, 0, (UnliddedCpu(2), 1), (wire, 2), (electronic, 2));
        Add("component_cpu_t3", chip, 3, 660, 650, 24, 33, 3, 86, 0, (UnliddedCpu(3), 1), (wire, 3), (electronic, 6));
        Add("component_cpu_t4", chip, 4, 980, 1000, 11, 50, 2, 83, 0, (UnliddedCpu(4), 1), (wire, 4), (electronic, 8));
        Add("component_cpu_t5", chip, 5, 1300, 1600, 759, 50, 2, 80, 0, (UnliddedCpu(5), 1), (wire, 5), (electronic, 7));
        Add("component_motherboard_t1", parts, 1, 120, 180, 25, 20, 6, 90, 0, (electronic, 1), (wire, 1), (plastic, 1));
        Add("component_motherboard_t2", parts, 2, 227, 350, 19, 25, 6, 88, 0, (electronic, 3), (wire, 2), (plastic, 2));
        Add("component_motherboard_t3", parts, 3, 440, 660, 27, 33, 4, 87, 0, (electronic, 7), (wire, 3), (plastic, 3));
        Add("component_motherboard_t4", parts, 4, 653, 980, 3, 50, 3, 86, 0, (electronic, 12), (wire, 4), (plastic, 4));
        Add("component_motherboard_t5", parts, 5, 867, 1310, 346, 100, 2, 85, 0, (electronic, 8), (wire, 5), (plastic, 5));
        Add("computer_case_t1", shell, 1, 100, 150, 0, 33, 6, 90, 118, (nut, 1));
        Add("computer_case_t2", shell, 2, 189, 290, 0, 50, 4, 89, 226, (nut, 2));
        Add("computer_case_t3", shell, 3, 367, 560, 0, 100, 3, 88, 463, (nut, 3));
        Add("computer_case_t4", shell, 4, 544, 820, 0, 100, 2, 87, 726, (nut, 4));
        Add("computer_case_t5", shell, 5, 722, 1090, 0, 200, 2, 86, 936, (nut, 5));
        foreach (var model in models.Where(model => model.Platform != null))
        {
            var part = model.Platform!;
            var original = result.First(recipe => recipe.OutputId == ComponentCatalog.LegacyModel(model.Owner, model.Tier).IntactId);
            var inputs = original.Materials.Select(input =>
                (input.Key == UnliddedCpu(model.Tier) ? part.DieId : input.Key, input.Value)).ToArray();
            result.Add(new ProductionRecipe(model.IntactId, original.Machine, model.Tier, part.Price,
                original.BlueprintPrice, original.ProcessFee, original.WorkPoints, original.BatchLimit,
                original.BaseYieldPercent, original.MetalPoints, inputs));
        }
        return Array.AsReadOnly(result.ToArray());
    }
}
