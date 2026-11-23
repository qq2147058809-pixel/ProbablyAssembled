using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Workroom;

namespace PCExpansion.Logic.Benchmark;

// A constructible, minimally complete ordinary machine, not a fabricated native item.
// One of each required whole part, each with the existing default internal recipe.
internal static class BenchmarkDemandPrototype
{
    internal static BenchmarkConfiguration Create(int tier)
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
            var item = new ComponentCatalog.Item(type, tier, false);
            if (ComponentCatalog.Find(item.Id) == null) throw new InvalidOperationException("Missing prototype catalog item.");
            hardware.Add(new BenchmarkHardware(entry.Kind, item.Id, tier));
            facts.Add(new MachinePartFacts(entry.Kind, tier, false));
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
