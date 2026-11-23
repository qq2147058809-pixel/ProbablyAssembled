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
internal sealed class BenchmarkResult
{
    internal readonly BenchmarkRefusal Refusal;
    internal readonly int Score, AlgorithmVersion;
    internal readonly bool PowerLimited, CoolingLimited;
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
    internal static BenchmarkResult Evaluate(BenchmarkConfiguration configuration)
    {
        if (!configuration.OrdinaryComputer) return new(BenchmarkRefusal.UnsupportedMachine);
        if (!configuration.Assessment.Complete) return new(BenchmarkRefusal.Incomplete);
        var hardware = configuration.Hardware;
        var cpus = hardware.Where(part => part.Kind == "cpu").ToArray();
        var gpus = hardware.Where(part => part.Kind == "gpu").OrderByDescending(part => part.Tier).ToArray();
        if (cpus.Length != 1 || gpus.Length < 1 || gpus.Length > 2 ||
            hardware.Any(part => part.Tier < 1 || part.Tier > 5 || string.IsNullOrWhiteSpace(part.ModelId)) ||
            !PositiveFinite(configuration.MemoryGiB) || !PositiveFinite(configuration.StorageGiB) ||
            !PositiveFinite(configuration.PowerRatio) || !PositiveFinite(configuration.CoolingRatio))
            return new(BenchmarkRefusal.UnknownConfiguration);
        // Harmonic mean makes the bottleneck visible while keeping either upgrade monotone.
        var cpu = BenchmarkCandidateV1.TierPoints(cpus[0].Tier);
        var gpu = BenchmarkCandidateV1.TierPoints(gpus[0].Tier) * gpus[0].GraphicsFactor;
        if (gpus.Length == 2) gpu += BenchmarkCandidateV1.SecondaryGpu * BenchmarkCandidateV1.TierPoints(gpus[1].Tier) * gpus[1].GraphicsFactor;
        var balanced = 2 * cpu * gpu / (cpu + gpu);
        var memory = configuration.MemoryGiB / (configuration.MemoryGiB + 16);
        var storage = configuration.StorageGiB / (configuration.StorageGiB + 512);
        var capacity = 1 + BenchmarkCandidateV1.MemoryWeight * memory + BenchmarkCandidateV1.StorageWeight * storage;
        var power = Math.Min(1, configuration.PowerRatio);
        var cooling = Math.Min(1, configuration.CoolingRatio);
        var score = (int)Math.Ceiling(BenchmarkCandidateV1.Scale * balanced * capacity * Math.Min(power, cooling));
        return new(BenchmarkRefusal.None, score, power < 1, cooling < 1);
    }
}
