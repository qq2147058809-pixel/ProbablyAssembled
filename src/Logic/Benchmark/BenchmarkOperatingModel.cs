using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion.Logic.Benchmark;

// Game-balance estimates, NOT measured CPU/GPU watts, temperature or airflow.
// PSU rating is the actual summed in-game capacitor rating supplied by the adapter.
internal readonly struct BenchmarkOperatingResult
{
    internal readonly bool Available;
    internal readonly double PowerRatio, CoolingRatio;
    internal BenchmarkOperatingResult(bool available, double powerRatio, double coolingRatio)
    { Available = available; PowerRatio = powerRatio; CoolingRatio = coolingRatio; }
}
internal static class BenchmarkOperatingModel
{
    internal const int Version = 1;
    private static readonly double[] CpuLoad = { 0, 20, 40, 65, 95, 125 };
    private static readonly double[] GpuLoad = { 0, 30, 60, 100, 160, 240 };
    private static readonly double[] CoolerCapacity = { 0, 25, 50, 80, 120, 160 };
    private static readonly double[] FanCapacity = { 0, 40, 75, 120, 180, 260 };
    internal const double PlatformLoad = 20;
    private static bool Tier(int value) => value >= 1 && value <= 5;
    internal static BenchmarkOperatingResult Evaluate(IEnumerable<BenchmarkHardware> hardware, double powerWatts)
    {
        var parts = hardware.ToArray();
        var cpus = parts.Where(part => part.Kind == "cpu").ToArray();
        var coolers = parts.Where(part => part.Kind == "cooler").ToArray();
        if (cpus.Length != 1 || coolers.Length != 1) return new(false, double.NaN, double.NaN);
        var available = TryRatios(cpus[0].Tier, parts.Where(part => part.Kind == "gpu").Select(part => part.Tier),
            powerWatts, coolers[0].Tier, parts.Where(part => part.Kind == "fan").Select(part => part.Tier), out var power, out var cooling);
        return new(available, power, cooling);
    }

    internal static bool TryRatios(int cpuTier, IEnumerable<int> gpuTiers, double psuRatedWatts,
        int coolerTier, IEnumerable<int> fanTiers, out double powerRatio, out double coolingRatio)
    {
        powerRatio = coolingRatio = double.NaN;
        var gpus = gpuTiers.ToArray(); var fans = fanTiers.ToArray();
        if (!Tier(cpuTier) || !Tier(coolerTier) || gpus.Length < 1 || gpus.Length > 2 ||
            fans.Length < 1 || fans.Length > 4 || !gpus.All(Tier) || !fans.All(Tier) ||
            psuRatedWatts <= 0 || double.IsNaN(psuRatedWatts) || double.IsInfinity(psuRatedWatts)) return false;
        var cpu = CpuLoad[cpuTier]; var graphics = gpus.Sum(tier => GpuLoad[tier]);
        powerRatio = psuRatedWatts / (PlatformLoad + cpu + graphics);
        // Extra case fans cannot fully substitute for an undersized CPU cooler.
        coolingRatio = Math.Min(CoolerCapacity[coolerTier] / cpu,
            (CoolerCapacity[coolerTier] + fans.Sum(tier => FanCapacity[tier])) / (cpu + graphics));
        return true;
    }
}
