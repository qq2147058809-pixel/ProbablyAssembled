using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

// Native IDs and economic inputs are mapped here. Recipes and arithmetic have one pure owner.
internal static partial class WorkroomComponentTemplates
{
    internal sealed partial class Template
    {
        internal string Name => Text(Key);
        internal string PartName(string kind) => Text(Key + "." + kind);
        internal readonly ComponentRecipe Rule;
        internal string Key => Rule.Key;
        internal string Stem => Rule.Stem;
        internal int BoardWidth => Rule.BoardWidth;
        internal int BoardHeight => Rule.BoardHeight;
        internal readonly string[] Kinds;
        internal Template(ComponentRecipe rule) { Rule = rule; Kinds = rule.Kinds.ToArray(); }
        internal int Count(string kind, int tier) => Rule.MaxCount(kind);
        internal int MaxCount(string kind) => Rule.MaxCount(kind);
        internal int MinCount(string kind) => Rule.MinCount(kind);
        internal int DefaultCount(string kind, int tier) => Rule.DefaultCount(kind, tier);
        internal bool PerformanceKind(string kind) => Rule.PerformanceKind(kind);
        internal int DamageWeight(string kind) => Rule.DamageWeight(kind);
    }
    internal sealed class PartDefinition
    {
        internal readonly ComponentDefinition Rule;
        internal readonly Template Family;
        internal string Kind => Rule.Kind;
        internal string Identifier => Rule.Identifier;
        internal string Specification => Rule.Specification;
        internal int Tier => Rule.Tier;
        internal int CapacityGB => Rule.CapacityGB;
        internal int ProcessingTier => Rule.ProcessingTier;
        internal readonly long? FixedValue;
        internal PartDefinition(ComponentDefinition rule)
        { Rule = rule; Family = All.Single(family => family.Rule == rule.Family); FixedValue = HardwareEconomyPrices.Part(rule.Identifier); }
    }
    internal static readonly IReadOnlyList<Template> All = Array.AsReadOnly(ComponentRecipes.All.Select(recipe => new Template(recipe)).ToArray());
    internal static readonly IReadOnlyList<PartDefinition> Definitions =
        Array.AsReadOnly(ComponentRecipes.Definitions.Select(definition => new PartDefinition(definition)).ToArray());
    private static readonly Dictionary<string, PartDefinition> byIdentifier = IndexDefinitions();
    internal static readonly IReadOnlyDictionary<string, long> Prices = new System.Collections.ObjectModel.ReadOnlyDictionary<string, long>(
        Definitions.ToDictionary(definition => definition.Identifier, definition => definition.FixedValue!.Value, StringComparer.Ordinal));
    private static Dictionary<string, PartDefinition> IndexDefinitions()
    {
        var result = new Dictionary<string, PartDefinition>(StringComparer.Ordinal);
        foreach (var definition in Definitions)
        { result.Add(ItemId(definition, false), definition); result.Add(ItemId(definition, true), definition); }
        return result;
    }
    internal static PartDefinition Definition(string id) => byIdentifier.TryGetValue(id, out var result) ? result :
        throw new InvalidOperationException("未知部件规格。");
    internal static PartDefinition DefaultPart(Template family, string kind, int tier) =>
        Definition(ComponentRecipes.DefaultPart(family.Rule, kind, tier).Identifier);
    internal static string ItemId(PartDefinition definition, bool broken) => definition.Identifier + (broken ? "_broken" : "");
    internal static string PartId(Template family, string kind, int tier) => ComponentRecipes.PartId(family.Rule, kind, tier);
    internal static string WholeId(Template family, int tier, bool broken) => ComponentRecipes.WholeId(family.Rule, tier, broken);
    internal static bool TryPart(string id, out Template family, out string kind, out int tier)
    {
        if (byIdentifier.TryGetValue(id, out var definition))
        { family = definition.Family; kind = definition.Kind; tier = definition.Tier; return true; }
        family = null!; kind = ""; tier = 0; return false;
    }
    internal static long StandardWholeValue(Template family, int tier) => ComponentRecipes.StandardWholeValue(family.Rule, tier, Prices);
    internal static long BaseValue(Template family, int tier) => StandardWholeValue(family, tier);
    internal static long MaximumWholeValue(Template family, int tier) => ComponentRecipes.MaximumWholeValue(family.Rule, tier, Prices);
    internal static long PartValue(Template family, string kind, int tier, long total) => ComponentRecipes.PartValue(family.Rule, kind, tier, total, Prices);
    internal static string Text(string key, params object[] args) => LanguageText.Get("workroom.component." + key, args);
    internal static bool TryWhole(string id, out Template family, out int tier, out bool broken)
    {
        var spec = ComponentCatalog.Find(id);
        family = All.FirstOrDefault(x => x.Stem == spec?.Owner.Stem)!;
        tier = spec?.Tier ?? 0; broken = spec?.Broken ?? false;
        return family != null;
    }
    internal static int RamTier(long capacity) => ComponentRecipes.RamTier(capacity);
    internal static int PsuWatts(int tier) => ComponentRecipes.PsuWatts(tier);
    internal static int PsuTier(long watts) => ComponentRecipes.PsuTier(watts);
}
