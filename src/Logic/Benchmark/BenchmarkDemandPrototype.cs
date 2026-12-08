using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Workroom;

namespace PCExpansion.Logic.Benchmark;

// A constructible, minimally complete ordinary machine, not a fabricated native item.
// One of each required whole part, each with the existing default internal recipe.
internal static class BenchmarkDemandPrototype
{
    internal static BenchmarkConfiguration Create(int tier, ComponentCatalog.Model? graphicsModel = null)
        => CreateForModels(tier, graphicsModel, null);
    internal static BenchmarkConfiguration CreateForModels(int tier, ComponentCatalog.Model? graphicsModel, ComponentCatalog.Model? cpu)
    {
        if (tier < 1 || tier > 5) throw new ArgumentOutOfRangeException(nameof(tier));
        var hardware = new List<BenchmarkHardware>();
        var facts = new List<MachinePartFacts>();
        foreach (var entry in new[] {
            (Kind: "motherboard", Stem: "component_motherboard"), (Kind: "cpu", Stem: "component_cpu"),
            (Kind: "cooler", Stem: "component_cooler"), (Kind: "gpu", Stem: "component_gpu"),
            (Kind: "ram", Stem: "component_ram"), (Kind: "storage", Stem: "component_hdd"),
            (Kind: "psu", Stem: "component_psu"), (Kind: "fan", Stem: "component_fan") })
        {
            var type = ComponentCatalog.All.Single(value => value.Stem == entry.Stem);
            var model = entry.Kind switch
            {
                "gpu" => graphicsModel,
                "cpu" => cpu,
                "motherboard" when cpu != null => ComponentCatalog.ModelsFor(type, tier).Single(board => ComponentCatalog.Compatible(board, cpu)),
                _ => null
            };
            var item = model == null ? new ComponentCatalog.Item(type, tier, false) : new ComponentCatalog.Item(model, false);
            if (ComponentCatalog.Find(item.Id) == null) throw new InvalidOperationException("Missing prototype catalog item.");
            hardware.Add(entry.Kind == "gpu" ? BenchmarkHardware.FromGpu(item, item.Model.Gpu!.StandardMemoryGB)
                : new BenchmarkHardware(entry.Kind, item.Id, tier));
            facts.Add(new MachinePartFacts(entry.Kind, item.Tier, false));
        }
        double Capacity(string family, string kind)
        {
            var recipe = ComponentRecipes.Family(family);
            return recipe.DefaultCount(kind, tier) * ComponentRecipes.DefaultPart(recipe, kind, tier).CapacityGB;
        }
        var psu = ComponentRecipes.Family("psu");
        var watts = psu.DefaultCount("power", tier) * ComponentRecipes.PsuWatts(ComponentRecipes.DefaultPart(psu, "power", tier).Tier);
        var operating = BenchmarkOperatingModel.Evaluate(hardware, watts);
        return new BenchmarkConfiguration(true, MachineAssessment.Assess(MachineLayout.Case, false, facts),
            hardware, Capacity("ram", "memory"), Capacity("ssd", "flash"), operating.PowerRatio, operating.CoolingRatio);
    }
}
