using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PCExpansion.Logic.Workroom;

internal enum ComponentAssemblyMode { Split, Assemble }
internal sealed class ComponentPartFacts
{
    internal readonly string Identifier, NodeIdentifier, Family, Kind, Specification, Slot;
    internal readonly int Count, NodeCount, SlotItemCount, Version, Tier, CapacityGB;
    internal readonly long Intact, Current, Value;
    internal readonly bool Composition, Machine, Broken, MetadataBroken;
    internal ComponentPartFacts(string id, string nodeId, string family, string kind, string spec, string slot,
        int count, int nodes, int slots, int version, int tier, int capacity, long intact, long current, long value,
        bool composition, bool machine, bool broken, bool? metadataBroken = null)
    { Identifier = id; NodeIdentifier = nodeId; Family = family; Kind = kind; Specification = spec; Slot = slot;
        Count = count; NodeCount = nodes; SlotItemCount = slots; Version = version; Tier = tier; CapacityGB = capacity;
        Intact = intact; Current = current; Value = value; Composition = composition; Machine = machine; Broken = broken; MetadataBroken = metadataBroken ?? broken; }
}
internal sealed class ComponentAssemblyInput
{
    internal readonly ComponentAssemblyMode Mode;
    internal readonly string Family;
    internal readonly bool Present, Whole, Protected, Broken, ExistingComposition;
    internal readonly int Count, NodeCount, SlotItemCount, Tier, Identity;
    internal readonly long Value, StandardResidual, IntactBaseline;
    internal readonly uint? Seed;
    internal readonly ComponentCatalog.Model? SourceModel;
    internal readonly IReadOnlyList<PlannedComponentPart>? FactorySplit;
    internal readonly IReadOnlyList<ComponentPartFacts> Parts;
    internal readonly IReadOnlyDictionary<string, long> Prices;
    internal ComponentAssemblyInput(ComponentAssemblyMode mode, string family, bool present, bool whole, bool protectedItem,
        bool broken, bool existing, int count, int nodes, int slots, int tier, int identity, long value,
        long residual, long intactBaseline, uint? seed, IEnumerable<ComponentPartFacts> parts,
        IReadOnlyDictionary<string, long> prices, ComponentCatalog.Model? sourceModel = null,
        IReadOnlyList<PlannedComponentPart>? factorySplit = null)
    {
        Mode = mode; Family = family; Present = present; Whole = whole; Protected = protectedItem; Broken = broken;
        ExistingComposition = existing; Count = count; NodeCount = nodes; SlotItemCount = slots; Tier = tier; Identity = identity;
        Value = value; StandardResidual = residual; IntactBaseline = intactBaseline; Seed = seed;
        SourceModel = sourceModel; FactorySplit = factorySplit;
        Parts = Array.AsReadOnly(parts.ToArray());
        Prices = new System.Collections.ObjectModel.ReadOnlyDictionary<string, long>(prices.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal));
    }
}
internal sealed class PlannedComponentPart
{
    internal readonly ComponentDefinition Definition;
    internal readonly long Intact;
    internal readonly bool Broken;
    internal PlannedComponentPart(ComponentDefinition definition, long intact, bool broken)
    { Definition = definition; Intact = intact; Broken = broken; }
}
internal sealed class ComponentAssemblyPlan
{
    internal readonly string Refusal, ProductIdentifier;
    internal readonly ComponentAssemblyMode Mode;
    internal readonly int Tier;
    internal readonly long Value;
    internal readonly bool Broken, ExistingComposition;
    internal readonly IReadOnlyList<PlannedComponentPart> CreatedParts;
    internal bool Allowed => Refusal.Length == 0;
    internal ComponentAssemblyPlan(ComponentAssemblyMode mode, string refusal, string product, int tier,
        long value, bool broken, bool existing, IEnumerable<PlannedComponentPart> created)
    { Mode = mode; Refusal = refusal; ProductIdentifier = product; Tier = tier; Value = value; Broken = broken;
        ExistingComposition = existing; CreatedParts = Array.AsReadOnly(created.ToArray()); }
}
internal static class ComponentAssembly
{
    internal static long BrokenValue(long intact) => intact == 0 ? 0 : Math.Max(1, intact / 5);
    internal static uint StableSeed(string family, int identity)
    {
        uint hash = 2166136261;
        foreach (var character in "component.damage.v1/" + family + "/" + identity.ToString(CultureInfo.InvariantCulture))
            hash = unchecked((hash ^ character) * 16777619);
        return hash == 0 ? 1 : hash;
    }
    private struct FixedRandom
    {
        private uint state;
        internal FixedRandom(uint seed) { state = seed == 0 ? 1 : seed; }
        internal uint Next(uint maximum) { state ^= state << 13; state ^= state >> 17; state ^= state << 5; return state % maximum; }
    }
    internal static bool ValidPart(ComponentPartFacts part)
    {
        if (!ComponentRecipes.TryPart(part.Identifier, out var definition)) return false;
        return part.Version == 3 && part.Intact >= 0 && part.Current >= 0 && part.Family == definition.Family.Key &&
            part.Kind == definition.Kind && part.Tier == definition.Tier && part.CapacityGB == definition.CapacityGB &&
            part.Specification == definition.Specification &&
            part.Identifier == definition.Identifier + (part.MetadataBroken ? "_broken" : "");
    }
    internal static bool ValidComposition(IReadOnlyList<ComponentPartFacts> parts)
    {
        if (parts.Count < 2 || parts.Count > 8) return false;
        var family = ComponentRecipes.All.FirstOrDefault(recipe => recipe.Key == parts[0].Family);
        if (family == null) return false;
        foreach (var part in parts)
            if (part.Count != 1 || part.NodeCount != 1 || part.SlotItemCount != 0 || part.Composition ||
                part.NodeIdentifier != part.Identifier || part.Family != family.Key || !ValidPart(part)) return false;
        return family.Kinds.All(kind => parts.Count(part => part.Kind == kind) >= family.MinCount(kind) &&
            parts.Count(part => part.Kind == kind) <= family.MaxCount(kind));
    }
    internal static bool AcceptsSlot(string slot, ComponentPartFacts incoming, IReadOnlyList<ComponentPartFacts> staged)
    {
        if (staged.Any(part => part.Slot == slot) || incoming.Count != 1 || incoming.NodeCount != 1 ||
            incoming.SlotItemCount != 0 || incoming.Composition || !ComponentRecipes.TryPart(incoming.Identifier, out var definition)) return false;
        if (slot == "entry.body") return definition.Kind == "body";
        var family = definition.Family;
        if (!ComponentRecipes.FitsSlot(definition, slot)) return false;
        if (definition.Kind == "body")
            return !staged.Any(part => part.Slot != slot && ComponentRecipes.Slots(family).Contains(part.Slot));
        return staged.Any(part => part.Slot == ComponentRecipes.Slot(family, "body") &&
            part.Family == family.Key && part.Kind == "body");
    }
    internal static bool CanAssemble(string key, IReadOnlyList<ComponentPartFacts> staged)
    {
        var family = ComponentRecipes.All.FirstOrDefault(recipe => recipe.Key == key);
        return family != null && staged.Any(part => part.Slot == ComponentRecipes.Slot(family, "body") &&
            part.Family == key && part.Kind == "body") &&
            family.Kinds.All(kind => staged.Count(part => ComponentRecipes.Slots(family).Contains(part.Slot) &&
                part.Kind == kind && part.Family == key) >= family.MinCount(kind));
    }
    internal static int EffectiveTier(IReadOnlyList<ComponentPartFacts> parts)
    {
        if (parts.Count == 0 || !ComponentRecipes.TryPart(parts[0].Identifier, out var first)) return 0;
        if (first.Family.Key == "ram") return ComponentRecipes.RamTier(parts.Sum(part => (long)part.CapacityGB));
        if (first.Family.Key == "psu") return ComponentRecipes.PsuTier(parts.Where(part =>
            ComponentRecipes.Definition(part.Identifier).Kind == "power").Sum(part => (long)ComponentRecipes.PsuWatts(ComponentRecipes.Definition(part.Identifier).Tier)));
        return parts.Select(part => ComponentRecipes.TryPart(part.Identifier, out var definition) &&
            first.Family.PerformanceKind(definition.Kind) ? definition.Tier : 0).Where(tier => tier > 0).DefaultIfEmpty(0).Min();
    }
    internal static string ProductIdentifier(ComponentRecipe family, int tier, bool broken, IReadOnlyList<ComponentPartFacts> parts) =>
        family.Key == "gpu" ? ComponentCatalog.ForCore(parts.Single(part => part.Kind == "core").Identifier)!.Identifier(broken) :
        ComponentRecipes.WholeId(family, tier, broken);
    internal static long Capacity(IReadOnlyList<ComponentPartFacts> parts) => parts.Sum(part => (long)part.CapacityGB);
    internal static long Value(IReadOnlyList<ComponentPartFacts> parts) => parts.Aggregate(0L, (sum, part) => checked(sum + part.Value));
    internal static int StandardGraphicsMemory(int tier) => tier switch
    { 1 => 8, 2 => 8, 3 => 12, 4 => 16, 5 => 32, _ => 0 };
    internal static double GraphicsPerformance(int tier, long memory) =>
        0.55 + 0.45 * Math.Min(1, (double)memory / StandardGraphicsMemory(tier));
    internal static decimal GraphicsCoreValue(ComponentPartFacts core, long coreValue, long usableMemory)
    {
        var standardGB = ComponentCatalog.ForCore(core.Identifier)?.Gpu?.StandardMemoryGB ?? StandardGraphicsMemory(core.Tier);
        return coreValue - .4m * coreValue * (1 - Math.Min(1m, (decimal)usableMemory / standardGB));
    }
    // Quote only: the core and saved card retain their real component values.
    internal static long GraphicsQuote(IReadOnlyList<ComponentPartFacts> parts)
    {
        var value = Value(parts);
        if (parts.Any(part => part.Broken) || !parts.Any(part => part.Family == "gpu")) return value;
        var core = parts.Single(part => part.Kind == "core");
        var memory = parts.Where(part => part.Kind == "memory" && !part.Broken).Sum(part => (long)part.CapacityGB);
        return (long)Math.Ceiling(value - core.Value + GraphicsCoreValue(core, core.Value, memory));
    }
    internal static long RatedPower(IReadOnlyList<ComponentPartFacts> parts, bool workingOnly = false) =>
        parts.Where(part => part.Family == "psu" && part.Kind == "power" && (!workingOnly || !part.Broken))
            .Sum(part => (long)ComponentRecipes.PsuWatts(part.Tier));
    private static int FactoryDamageCount(int parts, int percent) =>
        Math.Max(1, Math.Min(parts, (parts * percent + 99) / 100));

    internal static bool IsFactoryDamageCount(int parts, int count) =>
        count == FactoryDamageCount(parts, 25) || count == FactoryDamageCount(parts, 50) ||
        count == FactoryDamageCount(parts, 75);

    internal static IReadOnlyList<PlannedComponentPart> PlanSplit(ComponentRecipe family, int tier, long value,
        bool broken, uint seed, long standardResidual, long intactBaseline, IReadOnlyDictionary<string, long> prices,
        ComponentCatalog.Model? model = null)
    {
        if (value < 0) throw new InvalidOperationException("Invalid component value.");
        var budget = broken ? checked((long)((decimal)intactBaseline * value / standardResidual)) : value;
        var definitions = ComponentRecipes.FactoryParts(family, tier, model).ToArray();
        var standard = definitions.Sum(definition => prices[definition.Identifier]);
        var values = definitions.Select(definition => (long)((decimal)prices[definition.Identifier] * budget / standard)).ToArray();
        var remainder = checked(budget - values.Sum());
        if (remainder < 0) throw new InvalidOperationException("Component allocation exceeds its budget.");
        var core = Array.FindIndex(definitions, definition => family.Key == "ram" ? definition.Kind == "memory" : family.PerformanceKind(definition.Kind));
        values[core] = checked(values[core] + remainder);
        var damage = new bool[definitions.Length];
        if (broken)
        {
            var random = new FixedRandom(seed);
            var severity = random.Next(100);
            var fraction = severity < 50 ? 25 : severity < 85 ? 50 : 75;
            var count = FactoryDamageCount(definitions.Length, fraction);
            var pool = Enumerable.Range(0, definitions.Length).ToList();
            for (var i = 0; i < count; i++)
            {
                var cursor = (int)random.Next((uint)pool.Sum(index => family.DamageWeight(definitions[index].Kind)));
                var picked = pool[0];
                foreach (var index in pool)
                { cursor -= family.DamageWeight(definitions[index].Kind); if (cursor < 0) { picked = index; break; } }
                damage[picked] = true; pool.Remove(picked);
            }
        }
        return Array.AsReadOnly(definitions.Select((definition, index) => new PlannedComponentPart(definition, values[index], damage[index])).ToArray());
    }
    internal static ComponentAssemblyPlan Quote(ComponentAssemblyInput input)
    {
        var created = Array.Empty<PlannedComponentPart>();
        ComponentAssemblyPlan Refuse(string key) => new(input.Mode, key, "", 0, 0, false, input.ExistingComposition, created);
        var family = ComponentRecipes.All.FirstOrDefault(recipe => recipe.Key == input.Family);
        if (input.Mode == ComponentAssemblyMode.Split)
        {
            if (!input.Present) return Refuse("processing_need_target");
            if (!input.Whole || input.Protected || input.Count != 1 || input.NodeCount != 1 || input.SlotItemCount != 0 || family == null)
                return Refuse("processing_need_whole");
            if (input.ExistingComposition)
            {
                if (!ValidComposition(input.Parts) || input.Parts[0].Family != family.Key) return Refuse("unavailable");
                var effectiveTier = EffectiveTier(input.Parts);
                var damaged = input.Parts.Any(part => part.Broken);
                if (input.SourceModel?.Gpu != null && (input.Broken != damaged ||
                    input.SourceModel.Identifier(damaged) != ProductIdentifier(family, effectiveTier, damaged, input.Parts)))
                    return Refuse("unavailable");
                return new(input.Mode, "", "", effectiveTier, Value(input.Parts), damaged, true, created);
            }
            var planned = input.FactorySplit ?? PlanSplit(family, input.Tier, input.Value, input.Broken,
                input.Seed ?? StableSeed(input.Family, input.Identity), input.StandardResidual, input.IntactBaseline, input.Prices, input.SourceModel);
            return new(input.Mode, "", "", input.Tier, planned.Sum(part => part.Broken ? BrokenValue(part.Intact) : part.Intact),
                input.Broken, false, planned);
        }
        if (family == null || !input.Parts.Any(part => part.Kind == "body" && part.Family == family.Key))
            return Refuse("need_body");
        if (!CanAssemble(family.Key, input.Parts) || !ValidComposition(input.Parts)) return Refuse("missing");
        if (input.Parts.Any(part => !ComponentRecipes.FitsSlot(ComponentRecipes.Definition(part.Identifier), part.Slot))) return Refuse("wrong_slot");
        var tier = EffectiveTier(input.Parts);
        var broken = input.Parts.Any(part => part.Broken);
        return new(input.Mode, "", ProductIdentifier(family, tier, broken, input.Parts), tier, Value(input.Parts), broken, false, created);
    }
}
