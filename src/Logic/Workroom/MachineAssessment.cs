using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion.Logic.Workroom;

internal enum MachineDetectionStatus { Invalid, BodyBroken, InternalBroken, MissingParts, RamMismatch, TierSpan, Complete }
internal sealed class MachinePartFacts
{
    internal readonly string Kind;
    internal readonly int Tier;
    internal readonly bool Broken;
    internal MachinePartFacts(string kind, int tier, bool broken) { Kind = kind; Tier = tier; Broken = broken; }
}
internal sealed class MachineAssessmentResult
{
    internal readonly MachineDetectionStatus Status;
    internal readonly IReadOnlyList<MachinePartFacts> Parts;
    internal readonly IReadOnlyList<string> Missing;
    internal MachineAssessmentResult(MachineDetectionStatus status, IEnumerable<MachinePartFacts> parts, IEnumerable<string>? missing = null)
    { Status = status; Parts = Array.AsReadOnly(parts.ToArray()); Missing = Array.AsReadOnly((missing ?? Array.Empty<string>()).ToArray()); }
    internal bool Complete => Status == MachineDetectionStatus.Complete;
    internal bool Intact => Status != MachineDetectionStatus.Invalid && Status != MachineDetectionStatus.BodyBroken && Status != MachineDetectionStatus.InternalBroken;
    internal bool HighEnd => Intact && Parts.Any(part => part.Tier >= 5 || part.Tier == 4 && (part.Kind == "gpu" || part.Kind == "cpu"));
    internal bool HighContraband => Intact && Parts.Any(part => MachineAssessment.IsHighContrabandEligible(part.Kind, part.Tier));
    internal bool AllowsTierRange(int minimum, int maximum) => Complete && Parts.All(part => part.Tier >= minimum && part.Tier <= maximum);
    internal bool UpperShowcaseEligible => AllowsTierRange(3, 5) && Parts.Any(part => part.Tier >= 4);
}
internal static class MachineAssessment
{
    internal static bool IsHighContrabandEligible(string kind, int tier) =>
        tier == 5 && kind is "cpu" or "gpu";

    internal static MachineAssessmentResult Assess(string family, bool bodyBroken, IEnumerable<MachinePartFacts> source)
    {
        var parts = source.ToArray();
        if (bodyBroken) return new(MachineDetectionStatus.BodyBroken, parts);
        if (parts.Any(part => part.Broken)) return new(MachineDetectionStatus.InternalBroken, parts);
        var required = family == MachineLayout.Motherboard ? new[] { "cpu", "cooler", "gpu", "ram" } :
            new[] { "motherboard", "cpu", "cooler", "gpu", "ram", "storage", "psu", "fan" };
        var missing = required.Where(kind => !parts.Any(part => part.Kind == kind)).ToArray();
        if (missing.Length > 0) return new(MachineDetectionStatus.MissingParts, parts, missing);
        if (parts.Any(part => part.Tier < 1 || part.Tier > 5)) return new(MachineDetectionStatus.Invalid, parts);
        if (parts.Where(part => part.Kind == "ram").Select(part => part.Tier).Distinct().Count() > 1) return new(MachineDetectionStatus.RamMismatch, parts);
        if (parts.Max(part => part.Tier) - parts.Min(part => part.Tier) > 3) return new(MachineDetectionStatus.TierSpan, parts);
        return new(MachineDetectionStatus.Complete, parts);
    }
    internal static string? Label(IEnumerable<MachinePartFacts> source, IEnumerable<string> required)
    {
        var parts = source.ToArray();
        if (parts.Length == 0 || parts.Any(part => part.Broken) ||
            required.Any(kind => !parts.Any(part => part.Kind == kind)) ||
            parts.Max(part => part.Tier) - parts.Min(part => part.Tier) > 3 ||
            parts.Where(part => part.Kind == "ram").Select(part => part.Tier).Distinct().Count() > 1) return null;
        int Highest(string kind) => parts.Where(part => part.Kind == kind).Select(part => part.Tier).DefaultIfEmpty(0).Max();
        var cpu = Highest("cpu"); var gpu = Highest("gpu");
        if (cpu == 0 || gpu == 0) return null;
        var highest = parts.Max(part => part.Tier);
        if (cpu <= highest - 1 && gpu <= highest - 1) return "刀把机";
        var psu = Highest("psu");
        if (psu > 0 && psu >= Math.Max(cpu, gpu) - 1 &&
            parts.Where(part => part.Kind != "cpu" && part.Kind != "gpu" && part.Kind != "psu")
                .All(part => part.Tier < cpu && part.Tier < gpu)) return "性价比机器";
        return "整机";
    }
    internal static int ConfigurationTier(IEnumerable<MachinePartFacts> parts) => parts.Select(part => part.Tier).DefaultIfEmpty(0).Min();
    internal static (bool HighEnd, bool HighContraband) CaseTrade(bool bodyBroken, IEnumerable<MachinePartFacts> source)
    {
        var parts = source.ToArray();
        if (bodyBroken || parts.Any(part => part.Broken)) return (false, false);
        return (parts.Any(part => part.Tier >= 5 || part.Tier == 4 && (part.Kind == "gpu" || part.Kind == "cpu")),
            parts.Any(part => IsHighContrabandEligible(part.Kind, part.Tier)));
    }
    internal static int BonusPercent(string? label) => label switch { "整机" => 20, "性价比机器" => 30, "刀把机" => 10, _ => 0 };
    internal static long ApplyBonus(long value, int percent) => (long)Math.Ceiling(value * (1m + percent / 100m));
}
