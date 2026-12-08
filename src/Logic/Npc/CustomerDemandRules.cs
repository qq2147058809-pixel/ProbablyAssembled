using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Benchmark;

namespace PCExpansion.Logic.Npc;

internal enum HardwareRequirementMode { ExactModel, MinimumTier }
internal sealed class HardwareRequirement
{
    internal readonly string Kind, ModelId;
    internal readonly int Tier;
    internal readonly HardwareRequirementMode Mode;
    internal HardwareRequirement(string kind, HardwareRequirementMode mode, string modelId, int tier)
    { Kind = kind; Mode = mode; ModelId = modelId; Tier = tier; }
    internal bool Valid => (Kind == "cpu" || Kind == "gpu") &&
        (Mode == HardwareRequirementMode.ExactModel ? !string.IsNullOrWhiteSpace(ModelId) && Tier >= 1 && Tier <= 5 :
        Mode == HardwareRequirementMode.MinimumTier && Tier >= 1 && Tier <= 5);
    internal bool Matches(BenchmarkHardware part) => Valid && part.Kind == Kind &&
        (Mode == HardwareRequirementMode.ExactModel ? part.ModelId == ModelId && part.Tier == Tier : part.Tier >= Tier);
}
internal enum DemandRefusal { None, InvalidDemand, AlgorithmMismatch, UnavailableMachine, BelowScore, HardwareMismatch, MissingWorkload }
// Immutable generated demand. Persist it once per visit; never regenerate it on load.
internal sealed class ComputerDemand
{
    internal BenchmarkWorkload Workload { get; init; }
    internal readonly string VisitId, Faction;
    internal readonly int RequiredTier;
    internal readonly int MinimumScore, AlgorithmVersion, PremiumBasisPoints;
    internal readonly IReadOnlyList<HardwareRequirement> Requirements;
    internal ComputerDemand(string visitId, int minimumScore, int algorithmVersion,
        IEnumerable<HardwareRequirement> requirements, int premiumBasisPoints, string faction = FactionCommerceRules.Lower, int requiredTier = 0)
    {
        Faction = faction; RequiredTier = requiredTier;
        VisitId = visitId; MinimumScore = minimumScore; AlgorithmVersion = algorithmVersion;
        Requirements = Array.AsReadOnly(requirements.ToArray()); PremiumBasisPoints = premiumBasisPoints;
    }
    internal bool Procurement => Faction == FactionCommerceRules.Black && RequiredTier == 5 && MinimumScore == 0;
    internal bool Valid => !string.IsNullOrWhiteSpace(VisitId) && AlgorithmVersion > 0 &&
        Requirements.All(requirement => requirement.Valid) &&
        Requirements.Select(requirement => requirement.Kind).Distinct(StringComparer.Ordinal).Count() == Requirements.Count &&
        (Procurement ? Workload == BenchmarkWorkload.Overall && PremiumBasisPoints == 3000 + Requirements.Count * 1000 :
            MinimumScore > 0 && PremiumBasisPoints >= 0 && PremiumBasisPoints <= BenchmarkCandidateV1.MaximumPremiumBasisPoints &&
            (Requirements.Count > 0 || PremiumBasisPoints == 0)) &&
        (RequiredTier == 0 ? Faction == FactionCommerceRules.Lower :
            FactionCommerceRules.AllowsTier(Faction, RequiredTier, int.MaxValue)) &&
        (Faction != FactionCommerceRules.Black || Procurement);
}
internal static class CustomerDemandRules
{
    internal static DemandRefusal Accepts(ComputerDemand demand, BenchmarkConfiguration configuration)
        => AcceptsReport(demand, new BenchmarkReport(ComputerBenchmark.EvaluateNew(configuration), configuration.Hardware));

    internal static DemandRefusal AcceptsReport(ComputerDemand demand, BenchmarkReport report)
    {
        if (!demand.Valid) return DemandRefusal.InvalidDemand;
        var result = report.Result;
        if (!demand.Procurement && demand.AlgorithmVersion != result.AlgorithmVersion) return DemandRefusal.AlgorithmMismatch;
        if (!result.Available) return DemandRefusal.UnavailableMachine;
        var score = result.ScoreFor(demand.Workload);
        if (!score.HasValue) return DemandRefusal.MissingWorkload;
        if (!demand.Procurement && score.Value < demand.MinimumScore) return DemandRefusal.BelowScore;
        if (!demand.Requirements.All(requirement => report.Hardware.Any(requirement.Matches))) return DemandRefusal.HardwareMismatch;
        return DemandRefusal.None;
    }
    // Input is the ordinary final quote (including existing bonuses), never a previous premium quote.
    // This method changes no cash and must only be used after Accepts succeeds for the same item.
    internal static bool TryPrice(ComputerDemand demand, long ordinaryQuote, out long price)
    {
        price = 0;
        if (!demand.Valid || ordinaryQuote < 0) return false;
        var quoted = decimal.Round((decimal)ordinaryQuote * (10000 + demand.PremiumBasisPoints) / 10000, 0, MidpointRounding.AwayFromZero);
        if (quoted > long.MaxValue) return false;
        price = (long)quoted; return true;
    }
    internal static bool RepairMatches(string requiredKind, string requiredModel, string offeredKind,
        string offeredModel, bool complete, bool broken) =>
        !string.IsNullOrWhiteSpace(requiredKind) && !string.IsNullOrWhiteSpace(requiredModel) && complete && !broken &&
        string.Equals(requiredKind, offeredKind, StringComparison.Ordinal) && string.Equals(requiredModel, offeredModel, StringComparison.Ordinal);
}
