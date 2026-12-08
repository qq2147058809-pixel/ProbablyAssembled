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

    internal static (ComponentCatalog.Item ModelItem, long MemoryGB, long UsableMemoryGB) ReadOrdinaryGpu(
        WorkroomItemCodec.Snapshot item, ComponentCatalog.Item catalogItem)
    {
        if (item.Nodes[0].Composition is not { } parts)
        {
            var standard = catalogItem.Model.Gpu!.StandardMemoryGB;
            return (catalogItem, standard, standard);
        }

        // A saved assembly can retain its original shell ID. The installed core selects the model.
        var core = parts.Single(part => part.Nodes[0].Part?.Kind == "core");
        var model = ComponentCatalog.ForCore(core.Identifier)!;
        var modelItem = ComponentCatalog.Find(model.Identifier(catalogItem.Broken))!;
        long memory = 0, usableMemory = 0;
        foreach (var part in parts)
        {
            if (part.Nodes[0].Part is not { Kind: "memory" } chip) continue;
            memory += chip.CapacityGB;
            if (!part.Broken) usableMemory += chip.CapacityGB;
        }
        return (modelItem, memory, usableMemory);
    }

    private static void Add(WorkroomItemCodec.Snapshot item, List<BenchmarkHardware> hardware,
        ref double memory, ref double storage, ref double watts)
    {
        var catalog = ComponentCatalog.Find(item.Identifier);
        if (catalog?.Owner.Tag == ComponentCatalog.GpuTag)
        {
            var gpu = ReadOrdinaryGpu(item, catalog);
            hardware.Add(BenchmarkHardware.FromGpu(gpu.ModelItem, gpu.UsableMemoryGB));
            return;
        }
        var kind = CollectionHardwareProfiles.TryComponent(item.Identifier, out var profile) ? profile.Kind :
            WorkroomMachineAssembly.KindForTag(catalog?.Owner.Tag ?? "unknown");
        hardware.Add(new BenchmarkHardware(kind, item.Identifier, WorkroomComponentAssembly.Configuration(item)));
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
        var text = detailed ? LanguageText.Get("benchmark.total", result.Score) : LanguageText.Get("benchmark.compact", result.Score);
        var scores = result.Workloads;
        if (scores != null && scores.Limits == null)
        {
            text += "\n" + LanguageText.Get("benchmark.workloads", scores.Gaming, scores.Rendering);
            if (detailed && scores.BoardLimited) text += "\n" + LanguageText.Get("benchmark.board_limited");
        }
        if (detailed && result.PowerLimited) text += "\n" + LanguageText.Get("benchmark.power_limited");
        if (detailed && result.CoolingLimited) text += "\n" + LanguageText.Get("benchmark.cooling_limited");
        if (scores?.Limits is { } limits) text += "\n" + DescribeWorkloads(scores, limits);
        return text;
    }

    internal static string DescribeWorkloads(WorkloadScores scores, WorkloadLimits limits) =>
        LanguageText.Get("benchmark.workload_detail", LanguageText.Get("benchmark.gaming"), scores.Gaming, DescribeLimits(limits.Gaming)) +
        "\n" + LanguageText.Get("benchmark.workload_detail", LanguageText.Get("benchmark.rendering"), scores.Rendering, DescribeLimits(limits.Rendering));

    private static string DescribeLimits(BenchmarkLimit factors)
    {
        if (factors == BenchmarkLimit.None) return LanguageText.Get("benchmark.limit_none");
        var names = new List<string>(3);
        if ((factors & BenchmarkLimit.Motherboard) != 0) names.Add(LanguageText.Get("workroom.machine.motherboard"));
        if ((factors & BenchmarkLimit.Power) != 0) names.Add(LanguageText.Get("workroom.machine.psu"));
        if ((factors & BenchmarkLimit.Cooling) != 0) names.Add(LanguageText.Get("benchmark.limit_cooling"));
        return string.Join(LanguageText.Get("list.separator"), names);
    }
}
