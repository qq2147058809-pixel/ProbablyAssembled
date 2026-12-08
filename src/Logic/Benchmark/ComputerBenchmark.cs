using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Workroom;

namespace PCExpansion.Logic.Benchmark;

// Candidate v1 constants: game configuration points, not measured real-world performance.
// Native adapters supply actual configuration and the existing completeness assessment.
internal static class BenchmarkCandidateV1
{
    internal const int Version = 1;
    internal const double Scale = 1000, SecondaryGpu = 0.35;
    internal const double MemoryWeight = 0.15, StorageWeight = 0.05;
    internal const int MaximumPremiumBasisPoints = 2500;
    internal static double TierPoints(int tier) => tier >= 1 && tier <= 5 ? Math.Pow(1.65, tier - 1) : 0;
}
internal sealed class BenchmarkHardware
{
    internal readonly string Kind, ModelId;
    internal readonly int Tier;
    internal readonly double GraphicsFactor;
    internal BenchmarkHardware(string kind, string modelId, int tier, double graphicsFactor = 1)
    { Kind = kind; ModelId = modelId; Tier = tier; GraphicsFactor = graphicsFactor; }

    internal static BenchmarkHardware FromGpu(ComponentCatalog.Item item, long memoryGB)
    {
        var gpu = item.Model.Gpu!;
        var memoryFactor = 0.55 + 0.45 * Math.Min(1, (double)memoryGB / gpu.StandardMemoryGB);
        return new BenchmarkHardware("gpu", item.Model.IntactId, item.Tier, gpu.GraphicsFactor * memoryFactor);
    }
}
internal sealed class BenchmarkConfiguration
{
    internal readonly bool OrdinaryComputer;
    internal readonly MachineAssessmentResult Assessment;
    internal readonly IReadOnlyList<BenchmarkHardware> Hardware;
    internal readonly double MemoryGiB, StorageGiB, PowerRatio, CoolingRatio;
    internal BenchmarkConfiguration(bool ordinaryComputer, MachineAssessmentResult assessment,
        IEnumerable<BenchmarkHardware> hardware, double memoryGiB, double storageGiB,
        double powerRatio, double coolingRatio)
    {
        OrdinaryComputer = ordinaryComputer; Assessment = assessment;
        Hardware = Array.AsReadOnly(hardware.ToArray()); MemoryGiB = memoryGiB; StorageGiB = storageGiB;
        PowerRatio = powerRatio; CoolingRatio = coolingRatio;
    }
}
internal enum BenchmarkRefusal { None, UnsupportedMachine, Incomplete, UnknownConfiguration }
internal enum BenchmarkWorkload { Overall, Gaming, Rendering }
[Flags]
internal enum BenchmarkLimit { None = 0, Motherboard = 1, Power = 2, Cooling = 4 }

internal sealed record WorkloadLimits(BenchmarkLimit Gaming, BenchmarkLimit Rendering)
{
    internal bool BoardLimited => ((Gaming | Rendering) & BenchmarkLimit.Motherboard) != 0;
}

internal sealed record WorkloadScores(int Gaming, int Rendering, bool BoardLimited)
{
    // Reports from before per-workload attribution contain only BoardLimited.
    internal WorkloadLimits? Limits { get; init; }
}
internal sealed class BenchmarkResult
{
    internal readonly BenchmarkRefusal Refusal;
    internal readonly int Score, AlgorithmVersion;
    internal readonly bool PowerLimited, CoolingLimited;
    internal WorkloadScores? Workloads { get; init; }
    internal int? ScoreFor(BenchmarkWorkload workload) => workload switch
    { BenchmarkWorkload.Gaming => Workloads?.Gaming, BenchmarkWorkload.Rendering => Workloads?.Rendering, _ => Score };
    internal bool Available => Refusal == BenchmarkRefusal.None;
    internal BenchmarkResult(BenchmarkRefusal refusal, int score = 0, bool powerLimited = false, bool coolingLimited = false, int algorithmVersion = BenchmarkCandidateV1.Version)
    { Refusal = refusal; Score = score; PowerLimited = powerLimited; CoolingLimited = coolingLimited; AlgorithmVersion = algorithmVersion; }
}
internal sealed class BenchmarkReport
{
    internal readonly BenchmarkResult Result;
    internal readonly IReadOnlyList<BenchmarkHardware> Hardware;
    internal BenchmarkReport(BenchmarkResult result, IEnumerable<BenchmarkHardware> hardware)
    { Result = result; Hardware = Array.AsReadOnly(hardware.ToArray()); }
}
internal static class ComputerBenchmark
{
    private static bool PositiveFinite(double value) => value > 0 && !double.IsInfinity(value) && !double.IsNaN(value);
    internal static BenchmarkResult Evaluate(BenchmarkConfiguration configuration) => Calculate(configuration, false);
    internal static BenchmarkResult EvaluateNew(BenchmarkConfiguration configuration) => Calculate(configuration, ComponentCatalog.AmdEnabled);

    private static BenchmarkResult Calculate(BenchmarkConfiguration configuration, bool workloads)
    {
        if (!configuration.OrdinaryComputer) return new(BenchmarkRefusal.UnsupportedMachine);
        if (!configuration.Assessment.Complete) return new(BenchmarkRefusal.Incomplete);
        var hardware = configuration.Hardware;
        var cpus = hardware.Where(part => part.Kind == "cpu").ToArray();
        var gpus = hardware.Where(part => part.Kind == "gpu")
            .Select(part => BenchmarkCandidateV1.TierPoints(part.Tier) * part.GraphicsFactor)
            .OrderByDescending(points => points).ToArray();
        if (cpus.Length != 1 || gpus.Length < 1 || gpus.Length > 2 ||
            hardware.Any(part => part.Tier < 1 || part.Tier > 5 || string.IsNullOrWhiteSpace(part.ModelId)) ||
            !PositiveFinite(configuration.MemoryGiB) || !PositiveFinite(configuration.StorageGiB) ||
            !PositiveFinite(configuration.PowerRatio) || !PositiveFinite(configuration.CoolingRatio))
            return new(BenchmarkRefusal.UnknownConfiguration);
        // Harmonic mean makes the bottleneck visible while keeping either upgrade monotone.
        var cpu = BenchmarkCandidateV1.TierPoints(cpus[0].Tier);
        var gpu = gpus[0];
        if (gpus.Length == 2) gpu += BenchmarkCandidateV1.SecondaryGpu * gpus[1];
        var balanced = 2 * cpu * gpu / (cpu + gpu);
        var memory = configuration.MemoryGiB / (configuration.MemoryGiB + 16);
        var storage = configuration.StorageGiB / (configuration.StorageGiB + 512);
        var capacity = 1 + BenchmarkCandidateV1.MemoryWeight * memory + BenchmarkCandidateV1.StorageWeight * storage;
        var power = Math.Min(1, configuration.PowerRatio);
        var cooling = Math.Min(1, configuration.CoolingRatio);
        var score = (int)Math.Ceiling(BenchmarkCandidateV1.Scale * balanced * capacity * Math.Min(power, cooling));
        var result = new BenchmarkResult(BenchmarkRefusal.None, score, power < 1, cooling < 1);
        if (!workloads) return result;
        var cpuModel = ComponentCatalog.Find(cpus[0].ModelId)?.Model;
        var board = hardware.SingleOrDefault(part => part.Kind == "motherboard");
        if (cpuModel == null || board == null) return result;
        var supply = board.Tier switch { 1 => 25, 2 => 50, 3 => 80, 4 => 125, _ => 160 };
        var load = cpuModel.Platform?.Load ?? (cpuModel.Tier switch { 1 => 20, 2 => 40, 3 => 65, 4 => 95, _ => 125 });
        var boardRatio = Math.Min(1, (double)supply / load);
        var gamingLimit = LimitingFactors(.85 + .15 * boardRatio, power, cooling);
        var renderingLimit = LimitingFactors(.5 + .5 * boardRatio, power, cooling);
        var gameCpu = cpu * (cpuModel.Platform?.GameIndex ?? 100) / 100;
        var scale = BenchmarkCandidateV1.Scale * capacity;
        var gaming = (int)Math.Ceiling(scale * (2 * gameCpu * gpu / (gameCpu + gpu)) * gamingLimit.Ratio);
        var rendering = (int)Math.Ceiling(scale * cpu * (cpuModel.Platform?.RenderIndex ?? 100) / 100 * renderingLimit.Ratio);
        var limits = new WorkloadLimits(gamingLimit.Factors, renderingLimit.Factors);
        return new BenchmarkResult(BenchmarkRefusal.None, score, power < 1, cooling < 1)
        { Workloads = new WorkloadScores(gaming, rendering, limits.BoardLimited) { Limits = limits } };
    }

    private static (double Ratio, BenchmarkLimit Factors) LimitingFactors(double board, double power, double cooling)
    {
        var ratio = Math.Min(board, Math.Min(power, cooling));
        if (ratio == 1) return (ratio, BenchmarkLimit.None);

        // Board interpolation and operating ratios can round the same mathematical tie one ULP apart.
        bool AtMinimum(double candidate) => candidate < 1 && candidate - ratio <= ratio * 2.220446049250313e-16;
        var factors = BenchmarkLimit.None;
        if (AtMinimum(board)) factors |= BenchmarkLimit.Motherboard;
        if (AtMinimum(power)) factors |= BenchmarkLimit.Power;
        if (AtMinimum(cooling)) factors |= BenchmarkLimit.Cooling;
        return (ratio, factors);
    }
}
