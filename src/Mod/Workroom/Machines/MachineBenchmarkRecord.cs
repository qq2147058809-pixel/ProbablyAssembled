using System;
using System.Linq;
using System.Runtime.CompilerServices;
using Newtonsoft.Json.Linq;
using PCExpansion.Logic.Benchmark;
using static PCExpansion.ItemSnapshotCodec;

namespace PCExpansion;

// Reports belong to an immutable assembly, not to a visitor or a native pointer.
// Missing reports are derived lazily without mutating published snapshots. The
// existing machine codec includes that projection at the next normal write.
internal static class MachineBenchmarkRecord
{
    private const string Key = "Benchmark";
    private static readonly ConditionalWeakTable<WorkroomMachineAssembly.MachineInfo, BenchmarkReport> Reports = new();

    internal static BenchmarkReport Read(WorkroomMachineAssembly.MachineInfo info,
        WorkroomMachineAssembly.Assessment? assessment = null)
    {
        if (Reports.TryGetValue(info, out var report)) return report;
        if (info.Extra.TryGetValue(Key, StringComparison.Ordinal, out var saved))
            report = Parse(saved);
        else
        {
            var configuration = MachineBenchmark.Read(info, assessment ?? WorkroomMachineAssembly.Assess(info));
            report = new BenchmarkReport(ComputerBenchmark.Evaluate(configuration), configuration.Hardware);
        }
        Reports.Add(info, report);
        return report;
    }

    internal static void ValidateStored(WorkroomMachineAssembly.MachineInfo info)
    {
        if (info.Extra.TryGetValue(Key, StringComparison.Ordinal, out _)) Read(info);
    }

    internal static JObject Include(WorkroomMachineAssembly.MachineInfo info, JObject encoded)
    {
        if (info.Kind != WorkroomMachineAssembly.Case || encoded.Property(Key, StringComparison.Ordinal) != null) return encoded;
        var report = Read(info);
        var result = report.Result;
        encoded.Add(Key, new JObject {
            ["Version"] = 1, ["AlgorithmVersion"] = result.AlgorithmVersion,
            ["Refusal"] = (int)result.Refusal, ["Score"] = result.Score,
            ["PowerLimited"] = result.PowerLimited, ["CoolingLimited"] = result.CoolingLimited,
            ["Hardware"] = new JArray(report.Hardware.Select(part => new JObject {
                ["Kind"] = part.Kind, ["ModelId"] = part.ModelId, ["Tier"] = part.Tier }))
        });
        return encoded;
    }

    // Called only after validation/current-content checks, or inside native Refresh.
    // No inventory, identity, cash or published Document is changed.
    internal static void PersistNative(GameItem item, WorkroomMachineAssembly.MachineInfo info)
    {
        if (info.Kind == WorkroomMachineAssembly.Case && info.Extra.Property(Key, StringComparison.Ordinal) == null)
            item.state.GetTag(WorkroomMachineAssembly.Tag).SetString(ItemSnapshotCodec.Encode(info));
    }

    private static BenchmarkReport Parse(JToken saved)
    {
        var raw = Object(saved, "Version", "AlgorithmVersion", "Refusal", "Score", "PowerLimited", "CoolingLimited", "Hardware");
        var version = Int(raw, "AlgorithmVersion");
        var refusal = Int(raw, "Refusal");
        var score = Int(raw, "Score");
        var power = Bool(raw, "PowerLimited");
        var cooling = Bool(raw, "CoolingLimited");
        if (Int(raw, "Version") != 1 || version <= 0 ||
            refusal < (int)BenchmarkRefusal.None || refusal > (int)BenchmarkRefusal.UnknownConfiguration ||
            (refusal == (int)BenchmarkRefusal.None ? score <= 0 : score != 0 || power || cooling))
            throw Error("整机跑分记录无效");
        var hardware = Array(raw["Hardware"]).Select(token =>
        {
            var part = Object(token, "Kind", "ModelId", "Tier");
            return new BenchmarkHardware(Text(part, "Kind"), Text(part, "ModelId"), Int(part, "Tier"));
        }).ToArray();
        if (refusal == (int)BenchmarkRefusal.None &&
            (hardware.Count(part => part.Kind == "cpu") != 1 ||
             hardware.Count(part => part.Kind == "gpu") < 1 || hardware.Count(part => part.Kind == "gpu") > 2 ||
             hardware.Any(part => part.Tier < 1 || part.Tier > 5 || string.IsNullOrWhiteSpace(part.ModelId))))
            throw Error("整机跑分硬件摘要无效");
        return new BenchmarkReport(new BenchmarkResult((BenchmarkRefusal)refusal, score, power, cooling, version), hardware);
    }
}