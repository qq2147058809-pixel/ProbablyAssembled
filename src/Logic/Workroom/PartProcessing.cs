using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion.Logic.Workroom;

// Split and recycle are navigation tabs; their commands have separate owners.
internal enum PartProcessingMode { Disassemble, Repair, Recycle, Discard }

internal sealed class PartTargetFacts
{
    internal bool Present, Whole, ExtraWhole, Leaf, Broken, Protected, RepairableCase;
    internal int Count, Tier;
    internal string Family = "", Kind = "", CollectionTypeId = "";
    internal long Value, IntactValue;
}
internal sealed class PartMaterialQuote
{
    internal readonly string Id;
    internal readonly long Value;
    internal PartMaterialQuote(string id, long value) { Id = id; Value = value; }
}
internal sealed class PartProcessingPlan
{
    internal readonly string Refusal;
    internal readonly long IntactValue, Budget;
    internal readonly IReadOnlyList<MaterialRequirement> Materials;
    internal readonly IReadOnlyList<string> ConsumedRecordIds;
    internal bool Allowed => Refusal.Length == 0;
    internal PartProcessingPlan(string refusal, long intactValue, long budget,
        IEnumerable<MaterialRequirement> materials, IEnumerable<string> consumed)
    {
        Refusal = refusal; IntactValue = intactValue; Budget = budget;
        Materials = Array.AsReadOnly(materials.ToArray()); ConsumedRecordIds = Array.AsReadOnly(consumed.ToArray());
    }
}

internal static class PartProcessing
{
    internal static string Eligibility(PartProcessingMode mode, PartTargetFacts target)
    {
        if (mode != PartProcessingMode.Repair && mode != PartProcessingMode.Discard) return "processing_unavailable";
        if (!target.Present) return "processing_need_target";
        if (mode != PartProcessingMode.Repair && target.Protected) return "processing_unavailable";
        if (target.CollectionTypeId.Length != 0)
            return mode != PartProcessingMode.Repair ? "processing_unavailable" :
                !target.Broken ? "processing_already_intact" : "";
        if (target.Whole) return "processing_split_first";
        if (!target.ExtraWhole && !target.Leaf) return "processing_need_part";
        if (mode == PartProcessingMode.Repair)
            return target.ExtraWhole ? "processing_unrepairable" : !target.Broken ? "processing_already_intact" : "";
        if (mode != PartProcessingMode.Discard) return "processing_unavailable";
        return !target.Broken || target.RepairableCase || !target.ExtraWhole &&
            Requirements(target.Family, target.Kind, target.Tier).Count != 0
            ? "processing_discard_unrepairable_only" : "";
    }

    internal static IReadOnlyDictionary<string, int> Requirements(PartTargetFacts target) =>
        target.CollectionTypeId.Length != 0 ? CollectionCatalog.RepairMaterials(target.CollectionTypeId) :
            Requirements(target.Family, target.Kind, target.Tier);

    internal static IReadOnlyDictionary<string, int> Requirements(string family, string kind, int tier)
    {
        if (tier < 1 || tier > 5) throw new InvalidOperationException("Invalid processing tier.");
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        if (kind == "body")
        {
            switch (family)
            {
                case "gpu": result.Add("scrap_metal", 1); result.Add("printer_plastic", 1); break;
                case "ram": case "ssd": case "fan": result.Add("printer_plastic", 1); break;
                case "psu": result.Add("scrap_metal", 1); break;
                case "cooler": result.Add("nuts_metal", 1); break;
            }
        }
        else if (family == "fan" && kind == "rotor")
            result.Add("wire", new[] { 1, 3, 6, 9, 12 }[tier - 1]);
        else if (family == "cooler" && kind == "thermal")
            result.Add("nuts_metal", new[] { 2, 5, 12, 19, 26 }[tier - 1]);
        else if (family == "cooler" && kind == "fan")
        {
            result.Add("printer_plastic", 1);
            if (tier == 3) result.Add("wire", 1);
        }
        else if (family == "psu" && kind == "power")
        {
            var count = new[] { 1, 3, 5, 8, 13 }[tier - 1];
            result.Add("common_electronic", count); result.Add("wire", count);
        }
        return result;
    }

    internal static PartProcessingPlan Quote(PartProcessingMode mode, PartTargetFacts target,
        IReadOnlyList<PartMaterialQuote> quotes, IReadOnlyList<MaterialUnit> units, long cash, int recoveryPercent)
    {
        var materials = new List<MaterialRequirement>();
        var consumed = new List<string>();
        PartProcessingPlan Result(string refusal, long budget = 0) =>
            new(refusal, target.IntactValue, budget, materials, consumed);
        var refusal = Eligibility(mode, target);
        if (refusal.Length != 0) return Result(refusal);
        if (mode == PartProcessingMode.Repair)
        {
            var recipe = Requirements(target);
            if (recipe.Count == 0) return Result("processing_unrepairable");
            foreach (var requirement in recipe)
            {
                var selected = units.Where(unit => unit.MaterialId == requirement.Key)
                    .OrderBy(unit => unit.InRoom ? 0 : 1).ToArray();
                materials.Add(new MaterialRequirement(requirement.Key, requirement.Value, selected.LongLength));
                consumed.AddRange(selected.Take(requirement.Value).Select(unit => unit.RecordId));
            }
            if (materials.Any(material => material.Owned < material.Required))
            { consumed.Clear(); return Result("processing_missing_materials"); }
            return Result("");
        }
        var budget = Recycling.Budget(target.Value, recoveryPercent);
        if (target.Value != 0)
        {
            if (quotes.Count != 5 || quotes.Any(quote => quote.Value <= 0) ||
                quotes.Select(quote => quote.Id).Distinct(StringComparer.Ordinal).Count() != 5)
                throw new InvalidOperationException("Discard requires all five current material quotes.");
            if (quotes.Any(quote => quote.Value <= budget)) return Result("processing_discard_recoverable", budget: budget);
        }
        return Result("", budget: budget);
    }
}
