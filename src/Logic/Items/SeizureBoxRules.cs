using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace PCExpansion.Logic.Items;

/// <summary>Seeded seizure boxes with independent value bands and whole-component tiers.</summary>
internal static class SeizureBoxRules
{
    internal const int LargePrice = 1550, SmallPrice = 1150;
    // Independently solved over exact (tier, band, amount) cells in RadeonSupplyChecks.
    // This odds ratio restores the former 37.88512585% chance of any identifiable T5.
    private static double LargeT5Odds => ComponentCatalog.AmdEnabled ? 10.14174393 : 8.7355705960983;

    private static readonly ValueBand[] Bands =
    {
        new(50, 80, 250, true),
        new(90, 120, 675, false),
        new(120, 150, 75, true)
    };

    private sealed record ValueBand(int LowPercent, int HighPercent, int PerThousand, bool IncludesUpper);
    internal sealed record WholeModel(string Identifier, int Tier, int Value, double Weight);
    internal sealed record WholeType(string Stem, int Width, int Height, IReadOnlyList<WholeModel> Models)
    {
        internal WholeType(string stem, int width, int height, IReadOnlyList<int> values)
            : this(stem, width, height, values.Select((value, index) =>
                new WholeModel("pcrepair." + stem + "_t" + (index + 1), index + 1, value, 1)).ToArray()) { }

        internal IReadOnlyList<int> Values => Models.GroupBy(model => model.Tier)
            .OrderBy(group => group.Key).Select(group => group.First().Value).ToArray();
    }
    internal sealed record WholeChoice(WholeType Type, WholeModel Model)
    {
        public int Tier => Model.Tier;
    }
    internal sealed record LeafChoice(string Identifier, bool Broken, int Value, double Weight)
    {
        internal bool IdentifiableT5 { get; } = Identifier.EndsWith("_t5", StringComparison.Ordinal) ||
            Identifier.EndsWith("_t5_broken", StringComparison.Ordinal);
    }
    internal sealed record BoxPlan(List<WholeChoice> Whole, List<LeafChoice> Leaves, long Value);
    internal sealed record Combination(WholeChoice Whole, LeafChoice First, LeafChoice? Second, int Value, double Weight);
    internal sealed record ValueChoice(int Value, double Probability, Combination[] Combinations, double CombinationWeight);

    internal sealed class Catalog
    {
        internal readonly IReadOnlyList<WholeType> WholeTypes;
        internal readonly LeafChoice[] LargeLeaves, SmallLeaves;
        private readonly Lazy<ValueChoice[][][]> largeValues, smallValues;

        internal Catalog(IReadOnlyList<WholeType> wholeTypes, LeafChoice[] largeLeaves, LeafChoice[] smallLeaves)
        {
            WholeTypes = wholeTypes;
            LargeLeaves = largeLeaves;
            SmallLeaves = smallLeaves;
            if (largeLeaves.Length == 0 || Math.Abs(largeLeaves.Sum(choice => choice.Weight) - 1) > 0.000001 ||
                smallLeaves.Length == 0 || Math.Abs(smallLeaves.Sum(choice => choice.Weight) - 1) > 0.000001)
                throw new InvalidOperationException("江白子件权重未完整覆盖原有档位。");
            largeValues = new(() => BuildValues(true, WholeTypes, LargeLeaves));
            smallValues = new(() => BuildValues(false, WholeTypes, SmallLeaves));
        }

        internal IReadOnlyList<ValueChoice> ValuesFor(bool large, int tier, int band) =>
            (large ? largeValues.Value : smallValues.Value)[tier - 3][band];
    }

    internal static Random CreateRandom(string run, int slot, int day, bool large)
    {
        var source = "PCREPAIR_SECURITY_BOX_V1\n" + run + "\n" +
            slot.ToString(CultureInfo.InvariantCulture) + "\n" +
            day.ToString(CultureInfo.InvariantCulture) + "\n" + (large ? "large" : "small");
        using var hash = SHA256.Create();
        return new Random(BitConverter.ToInt32(hash.ComputeHash(Encoding.UTF8.GetBytes(source)), 0));
    }

    internal static int TierWeight(bool large, int tier) => large ? tier switch
    {
        3 => 57, 4 => 40, 5 => 3, _ => 0
    } : tier switch
    {
        3 => 80, 4 => 20, _ => 0
    };

    private static ValueChoice[][][] BuildValues(bool large, IReadOnlyList<WholeType> types, LeafChoice[] leaves)
    {
        var width = large ? 10 : 5;
        var leafCount = large ? 2 : 1;
        var fittingTypes = types.Where(type => type.Width * type.Height + leafCount <= width * 3 &&
            (type.Width <= width && type.Height <= 3 || type.Height <= width && type.Width <= 3)).ToArray();
        var price = large ? LargePrice : SmallPrice;
        // Candidate totals are integer prices. Keep the original enumeration order within each band.
        var eligible = new bool[price * Bands.Max(band => band.HighPercent) / 100 + 1];
        foreach (var band in Bands)
        {
            var low = (int)Math.Ceiling(price * band.LowPercent / 100d);
            var high = price * band.HighPercent / 100d;
            for (var amount = low; amount < high || band.IncludesUpper && amount == high; amount++)
                eligible[amount] = true;
        }
        bool FitsBand(int amount) => (uint)amount < (uint)eligible.Length && eligible[amount];
        var largeT5Odds = LargeT5Odds;

        return Enumerable.Range(3, large ? 3 : 2).Select(tier =>
        {
            var combinations = new List<Combination>();
            foreach (var type in fittingTypes)
            foreach (var model in type.Models.Where(candidate => candidate.Tier == tier))
            {
                var whole = new WholeChoice(type, model);
                foreach (var first in leaves)
                {
                    var value = model.Value + first.Value;
                    var weight = model.Weight * first.Weight;
                    if (!large)
                    {
                        if (FitsBand(value)) combinations.Add(new Combination(whole, first, null, value, weight));
                    }
                    else foreach (var second in leaves)
                    {
                        var amount = value + second.Value;
                        if (!FitsBand(amount)) continue;
                        // T5 whole cells are certain already. In a mixed cell apply the tilt
                        // once, including when both leaves are T5. Amount selection is separate.
                        var odds = tier < 5 && (first.IdentifiableT5 || second.IdentifiableT5) ? largeT5Odds : 1;
                        combinations.Add(new Combination(whole, first, second, amount, weight * second.Weight * odds));
                    }
                }
            }

            var byValue = combinations.GroupBy(choice => choice.Value).OrderBy(group => group.Key).ToArray();
            return Bands.Select(band => CalibrateBand(price, tier, band, byValue)).ToArray();
        }).ToArray();
    }

    private static ValueChoice[] CalibrateBand(int price, int tier, ValueBand band, IGrouping<int, Combination>[] byValue)
    {
        var low = price * band.LowPercent / 100d;
        var high = price * band.HighPercent / 100d;
        var midpoint = (low + high) / 2;
        var groups = byValue.Where(group => group.Key >= low &&
            (group.Key < high || band.IncludesUpper && group.Key == high)).ToArray();
        if (groups.Length == 0 || groups[0].Key > midpoint || groups[^1].Key < midpoint)
            throw new InvalidOperationException($"江白盒生成失败：{price} C 的 T{tier} 在 {low}–{high} C 区间无法达到目标均值。");

        var choices = new ValueChoice[groups.Length];
        double left = low, mean = 0;
        for (var index = 0; index < groups.Length; index++)
        {
            var value = groups[index].Key;
            var right = index == groups.Length - 1 ? high : (value + groups[index + 1].Key) / 2d;
            var probability = (right - left) / (high - low);
            var combinations = groups[index].ToArray();
            choices[index] = new ValueChoice(value, probability, combinations, combinations.Sum(choice => choice.Weight));
            mean += value * probability;
            left = right;
        }

        // Nearest attainable values approximate a uniform target. Mixing in one endpoint
        // removes the small bias from missing amounts, while keeping every result in its band.
        if (Math.Abs(midpoint - mean) > 1e-12)
        {
            var endpoint = mean < midpoint ? choices.Length - 1 : 0;
            var correction = (midpoint - mean) / (choices[endpoint].Value - mean);
            for (var index = 0; index < choices.Length; index++)
                choices[index] = choices[index] with
                {
                    Probability = choices[index].Probability * (1 - correction) + (index == endpoint ? correction : 0)
                };
        }
        return choices;
    }

    internal static BoxPlan? PlanBox(Random rng, bool large, Catalog catalog)
    {
        if (catalog.WholeTypes.Count == 0) return null;
        var band = 0;
        var bandRoll = rng.Next(0, 1000);
        while (bandRoll >= Bands[band].PerThousand)
        {
            bandRoll -= Bands[band].PerThousand;
            band++;
        }

        var tier = 3;
        var tierRoll = rng.Next(0, 100);
        while (tierRoll >= TierWeight(large, tier))
        {
            tierRoll -= TierWeight(large, tier);
            tier++;
        }

        var values = catalog.ValuesFor(large, tier, band);
        var valueRoll = rng.NextDouble();
        var amount = values[^1];
        foreach (var candidate in values)
        {
            valueRoll -= candidate.Probability;
            if (valueRoll >= 0) continue;
            amount = candidate;
            break;
        }

        var combinationRoll = rng.NextDouble() * amount.CombinationWeight;
        var chosen = amount.Combinations[^1];
        foreach (var candidate in amount.Combinations)
        {
            combinationRoll -= candidate.Weight;
            if (combinationRoll >= 0) continue;
            chosen = candidate;
            break;
        }

        var leaves = new List<LeafChoice> { chosen.First };
        if (chosen.Second is { } second) leaves.Add(second);
        return new BoxPlan(new List<WholeChoice> { chosen.Whole }, leaves, amount.Value);
    }
}
