using System;
using System.Collections.Generic;
using System.Globalization;
using PCExpansion.Logic.Benchmark;

namespace PCExpansion.Logic.Npc;

// Native client identifiers persist the complete demand, not a seed that changes with progression.
internal static class BenchmarkVisitorRules
{
    internal const string FactionPrefix = "pcrepair.benchmark_visitor.v2/";
    internal static bool IsIdentity(string id) => id.StartsWith(FactionPrefix, StringComparison.Ordinal);

    internal static int MinimumScore(BenchmarkResult reference, BenchmarkWorkload workload) =>
        Math.Max(1, reference.ScoreFor(workload)!.Value * (workload == BenchmarkWorkload.Overall ? 90 : 97) / 100);

    internal static string Identity(ComputerDemand demand, int budget)
    {
        if (!demand.Valid || demand.RequiredTier <= 0 || budget <= 0) throw new ArgumentException("Invalid benchmark visitor demand.");
        var cpu = "-"; var gpu = "-";
        foreach (var requirement in demand.Requirements)
        {
            if (requirement.Mode != HardwareRequirementMode.ExactModel || requirement.ModelId.Contains("/"))
                throw new ArgumentException("Visitor identities require exact catalog models.");
            if (requirement.Kind == "cpu") cpu = requirement.ModelId;
            else gpu = requirement.ModelId;
        }
        return FactionPrefix + demand.VisitId + "/" + demand.AlgorithmVersion.ToString(CultureInfo.InvariantCulture) + "/" +
            demand.MinimumScore.ToString(CultureInfo.InvariantCulture) + "/" + budget.ToString(CultureInfo.InvariantCulture) + "/" +
            demand.PremiumBasisPoints.ToString(CultureInfo.InvariantCulture) + "/" + cpu + "/" + gpu +
            "/" + demand.Faction + "/" + demand.RequiredTier.ToString(CultureInfo.InvariantCulture) +
            (demand.Workload == BenchmarkWorkload.Overall ? "" : demand.Workload == BenchmarkWorkload.Gaming ? "/game" : "/render");
    }

    internal static ComputerDemand Read(string id, out int budget)
    {
        budget = 0;
        var fields = IsIdentity(id) ? id.Substring(FactionPrefix.Length).Split('/') : Array.Empty<string>();
        if (fields.Length is not (9 or 10) || !Guid.TryParseExact(fields[0], "N", out _) ||
            !int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out var version) ||
            !int.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out var score) ||
            !int.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out budget) || budget <= 0 ||
            !int.TryParse(fields[4], NumberStyles.None, CultureInfo.InvariantCulture, out var premium))
            throw new InvalidOperationException("Invalid saved benchmark visitor; demand must not be rerolled.");
        var requirements = new List<HardwareRequirement>();
        for (var i = 5; i <= 6; i++)
        {
            if (fields[i] == "-") continue;
            var model = ComponentCatalog.Find(fields[i]);
            var kind = i == 5 ? "cpu" : "gpu";
            if (model == null || model.Broken || model.Owner.Tag != (i == 5 ? ComponentCatalog.CpuTag : ComponentCatalog.GpuTag))
                throw new InvalidOperationException("Invalid benchmark visitor hardware model.");
            requirements.Add(new HardwareRequirement(kind, HardwareRequirementMode.ExactModel, fields[i], model.Tier));
        }
        var faction = fields[7];
        var tier = 0;
        if (!int.TryParse(fields[8], NumberStyles.None, CultureInfo.InvariantCulture, out tier) || tier < 1)
            throw new InvalidOperationException("Invalid saved visitor tier; demand must not be rerolled.");
        var demand = new ComputerDemand(fields[0], score, version, requirements, premium, faction, tier)
        {
            Workload = fields.Length == 9 ? BenchmarkWorkload.Overall : fields[9] switch
            {
                "game" => BenchmarkWorkload.Gaming, "render" => BenchmarkWorkload.Rendering,
                _ => throw new InvalidOperationException("Invalid saved benchmark workload.")
            }
        };
        if (!demand.Valid) throw new InvalidOperationException("Invalid saved benchmark demand.");
        return demand;
    }
}

// Shared generation policy. Published identities are read without consulting the current day.
internal static class FactionCommerceRules
{
    internal const string Lower = "FACTION_LOWER_LEVEL", Upper = "FACTION_UPPER_LEVEL", Black = "FACTION_BLACK_MARKET";
    internal static bool Available(string faction, int day) => day >= 1 &&
        (faction == Lower || faction == Upper && day >= 5 || faction == Black && day >= 12);
    internal static bool AllowsTier(string faction, int tier, int day) => Available(faction, day) &&
        (faction == Lower ? tier >= 1 && tier <= (day >= 5 ? 3 : 2) :
         faction == Upper ? tier >= 3 && tier <= (day >= 12 ? 5 : 3) : tier == 5);
    internal static int TierWeight(string faction, int tier, int day) => !AllowsTier(faction, tier, day) ? 0 :
        faction == Lower ? tier == 3 ? 10 : 45 : 1;
    internal static int PickTier(string faction, int day, int roll)
    {
        var total = TotalWeight(faction, day);
        if (roll < 0 || roll >= total) throw new ArgumentOutOfRangeException(nameof(roll));
        for (var tier = 1; tier <= 5; tier++)
        {
            roll -= TierWeight(faction, tier, day);
            if (roll < 0) return tier;
        }
        throw new InvalidOperationException("No eligible commerce tier.");
    }
    internal static int TotalWeight(string faction, int day)
    {
        var total = 0;
        for (var tier = 1; tier <= 5; tier++) total += TierWeight(faction, tier, day);
        return total;
    }
    internal static double PositiveReputation(string faction, bool ours, double value) =>
        ours && faction == Black && value > 0 ? value * 0.5 : value;
}