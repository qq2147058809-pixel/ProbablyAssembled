using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion.Logic.Workroom;

internal enum MachineBodyKind { Motherboard, Case }
internal enum RepairRefusal { None, NeedBody, SplitFirst, AlreadyIntact, HighTier, MissingMaterials }

internal sealed class BodyFacts
{
    internal readonly bool Present, MatchesFamily, Bare, Locked, Broken;
    internal readonly int Count, Tier;
    internal readonly string IntactId;
    internal readonly long IntactValue;
    internal BodyFacts(bool present, bool matchesFamily, int count, bool bare, bool locked,
        bool broken, int tier, string intactId, long intactValue)
    {
        Present = present; MatchesFamily = matchesFamily; Count = count; Bare = bare; Locked = locked;
        Broken = broken; Tier = tier; IntactId = intactId; IntactValue = intactValue;
    }
}

// Each input is one eligible physical unit. Game custody/borrowed-item checks belong to its adapter.
internal sealed class MaterialUnit
{
    internal readonly string RecordId, MaterialId;
    internal readonly bool InRoom;
    internal MaterialUnit(string recordId, string materialId, bool inRoom)
    { RecordId = recordId; MaterialId = materialId; InRoom = inRoom; }
}

internal sealed class MaterialRequirement
{
    internal readonly string Id;
    internal readonly int Required;
    internal readonly long Owned;
    internal MaterialRequirement(string id, int required, long owned)
    { Id = id; Required = required; Owned = owned; }
}

internal sealed class RepairPlan
{
    internal readonly RepairRefusal Refusal;
    internal readonly string IntactId;
    internal readonly long IntactValue;
    internal readonly IReadOnlyList<MaterialRequirement> Materials;
    internal readonly IReadOnlyList<string> ConsumedRecordIds;
    internal bool Allowed => Refusal == RepairRefusal.None;
    internal RepairPlan(RepairRefusal refusal, string intactId, long intactValue,
        IEnumerable<MaterialRequirement> materials, IEnumerable<string> consumedRecordIds)
    {
        Refusal = refusal; IntactId = intactId; IntactValue = intactValue;
        Materials = Array.AsReadOnly(materials.ToArray());
        ConsumedRecordIds = Array.AsReadOnly(consumedRecordIds.ToArray());
    }
}

// Quotes contain the complete private material decision; they never mutate an inventory.
internal static class MachineRepair
{
    internal static RepairPlan Quote(MachineBodyKind kind, BodyFacts body, bool highTierCaseUnlocked,
        IReadOnlyList<MaterialUnit> materials)
    {
        RepairPlan Refuse(RepairRefusal reason) => new RepairPlan(reason, "", 0,
            Array.Empty<MaterialRequirement>(), Array.Empty<string>());
        if (!body.Present || !body.MatchesFamily || body.Count != 1) return Refuse(RepairRefusal.NeedBody);
        if (!body.Bare || body.Locked) return Refuse(RepairRefusal.SplitFirst);
        if (!body.Broken) return Refuse(RepairRefusal.AlreadyIntact);
        var family = kind == MachineBodyKind.Motherboard ? "motherboard" : "case";
        if (!BodyRepairAllowed(family, body.Tier, highTierCaseUnlocked)) return Refuse(RepairRefusal.HighTier);
        var requirements = new List<MaterialRequirement>();
        var consumed = new List<string>();
        var enough = true;
        foreach (var recipe in BodyRecipe(family, body.Tier))
        {
            // LINQ's stable ordering preserves the existing order within room and box custody.
            var candidates = materials.Where(unit => unit.MaterialId == recipe.Key)
                .OrderBy(unit => unit.InRoom ? 0 : 1).ToArray();
            requirements.Add(new MaterialRequirement(recipe.Key, recipe.Value, candidates.LongLength));
            enough &= candidates.Length >= recipe.Value;
            consumed.AddRange(candidates.Take(recipe.Value).Select(unit => unit.RecordId));
        }
        return new RepairPlan(enough ? RepairRefusal.None : RepairRefusal.MissingMaterials,
            body.IntactId, body.IntactValue, requirements, enough ? consumed : Array.Empty<string>());
    }

    internal static bool BodyRepairAllowed(string family, int tier, bool highTierCaseUnlocked) =>
        (family == "motherboard" || family == "case") && tier >= 1 && tier <= 5 &&
        (tier <= 3 || family == "case" && highTierCaseUnlocked);

    internal static IReadOnlyDictionary<string, int> BodyRecipe(string family, int tier)
    {
        if ((family != "motherboard" && family != "case") || tier < 1 || tier > 5 || tier > 3 && family != "case")
            throw new InvalidOperationException("本体维修配方档位无效。");
        if (tier == 4) return new Dictionary<string, int>(StringComparer.Ordinal)
            { ["scrap_metal"] = 2, ["metal_ingot"] = 2, ["printer_plastic"] = 1, ["nuts_metal"] = 1 };
        if (tier == 5) return new Dictionary<string, int>(StringComparer.Ordinal)
            { ["scrap_metal"] = 3, ["metal_ingot"] = 3, ["printer_plastic"] = 2, ["nuts_metal"] = 2, ["common_electronic"] = 2 };
        return (family == "motherboard"
            ? new[] { "common_electronic", "wire", "nuts_metal" }
            : new[] { "scrap_metal", "metal_ingot", "printer_plastic" }).Take(tier)
            .ToDictionary(id => id, _ => 1, StringComparer.Ordinal);
    }
}
