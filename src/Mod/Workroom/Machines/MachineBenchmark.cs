using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Benchmark;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

// Read the saved assembly report. A legacy native assembly is supplemented once.
// Every query, including sale commit, checks current native identity and saved content.
// Unchanged validated content shares the existing bounded machine-facts cache.
internal static class MachineBenchmark
{
    internal static BenchmarkReport? Capture(GameItem item)
    {
        return WorkroomMachineFacts.Read(item)?.Benchmark;
    }

    internal static BenchmarkConfiguration Read(WorkroomMachineAssembly.MachineInfo info,
        WorkroomMachineAssembly.Assessment assessment)
    {
        var pure = new MachineAssessmentResult((MachineDetectionStatus)assessment.Status,
            assessment.Parts.Select(part => new MachinePartFacts(
                WorkroomMachineAssembly.KindForTag(part.TypeTag), part.Tier, part.Broken)), assessment.Missing);
        var ordinary = info.Kind == WorkroomMachineAssembly.Case;
        var hardware = new List<BenchmarkHardware>();
        double memory = 0, storage = 0, watts = 0;
        // Dedicated machines do not enter the ordinary-machine recipe traversal.
        if (ordinary) Collect(info, hardware, ref memory, ref storage, ref watts);
        var operating = BenchmarkOperatingModel.Evaluate(hardware, watts);
        return new BenchmarkConfiguration(ordinary, pure, hardware, memory, storage,
            operating.PowerRatio, operating.CoolingRatio);
    }

    private static void Collect(WorkroomMachineAssembly.MachineInfo info, List<BenchmarkHardware> hardware,
        ref double memory, ref double storage, ref double watts)
    {
        if (info.Kind == WorkroomMachineAssembly.Motherboard)
            Add(info.Body, hardware, ref memory, ref storage, ref watts);
        foreach (var part in info.Parts)
        {
            if (part.Item.Nodes[0].Machine is { } nested)
                Collect(nested, hardware, ref memory, ref storage, ref watts);
            else Add(part.Item, hardware, ref memory, ref storage, ref watts);
        }
    }

    private static void Add(WorkroomItemCodec.Snapshot item, List<BenchmarkHardware> hardware,
        ref double memory, ref double storage, ref double watts)
    {
        var kind = CollectionHardwareProfiles.TryComponent(item.Identifier, out var profile) ? profile.Kind :
            WorkroomMachineAssembly.KindForTag(ComponentCatalog.Find(item.Identifier)?.Owner.Tag ?? "unknown");
        var effectiveTier = WorkroomComponentAssembly.Configuration(item);
        var modelId = item.Identifier;
        // A rebuilt GPU retains its old outer identifier. Its actual core selects
        // the catalog model for demands; cosmetic shells cannot satisfy a model.
        // Collection GPUs keep their distinct profile identity and are not recipes.
        if (kind == "gpu" && item.Nodes[0].Composition != null && effectiveTier >= 1 && effectiveTier <= 5 &&
            WorkroomComponentTemplates.TryWhole(item.Identifier, out var gpuFamily, out _, out _) && gpuFamily.Key == "gpu")
            modelId = WorkroomComponentTemplates.WholeId(gpuFamily, effectiveTier, false);
        var graphicsFactor = 1.0;
        if (kind == "gpu" && item.Nodes[0].Composition is { } gpuParts)
        {
            var memoryGb = gpuParts.Where(part => !part.Broken && part.Nodes[0].Part?.Kind == "memory")
                .Sum(part => (long)part.Nodes[0].Part!.CapacityGB);
            graphicsFactor = ComponentAssembly.GraphicsPerformance(effectiveTier, memoryGb);
        }
        hardware.Add(new BenchmarkHardware(kind, modelId, effectiveTier, graphicsFactor));
        if (kind == "ram") memory += WorkroomComponentAssembly.Capacity(item);
        if (kind == "storage") storage += WorkroomComponentAssembly.Capacity(item);
        if (kind != "psu") return;
        if (item.Nodes[0].Composition is { } composition)
            watts += ComponentAssembly.RatedPower(ComponentFacts.Parts(composition), true);
        else if (WorkroomComponentTemplates.TryWhole(item.Identifier, out var family, out var tier, out _))
            watts += family.DefaultCount("power", tier) *
                WorkroomComponentTemplates.PsuWatts(WorkroomComponentTemplates.DefaultPart(family, "power", tier).Tier);
        else watts = double.NaN;
    }

    internal static string Describe(WorkroomMachineAssembly.MachineInfo info,
        WorkroomMachineAssembly.Assessment assessment, bool detailed = true)
    {
        if (info.Kind != WorkroomMachineAssembly.Case) return "";
        var result = MachineBenchmarkRecord.Read(info, assessment).Result;
        if (!result.Available) return result.Refusal == BenchmarkRefusal.Incomplete
            ? LanguageText.Get("benchmark.incomplete") : LanguageText.Get("benchmark.unknown");
        if (!detailed) return LanguageText.Get("benchmark.compact", result.Score);
        var text = LanguageText.Get("benchmark.total", result.Score);
        if (result.PowerLimited) text += "\n" + LanguageText.Get("benchmark.power_limited");
        if (result.CoolingLimited) text += "\n" + LanguageText.Get("benchmark.cooling_limited");
        return text;
    }
}
