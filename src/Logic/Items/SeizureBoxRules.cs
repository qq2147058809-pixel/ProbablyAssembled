using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace PCExpansion.Logic.Items;

/// <summary>Fixed seeded seizure-box plans from ordinary catalog values and dimensions.</summary>
internal static class SeizureBoxRules
{
    internal const int LargePrice = 850, SmallPrice = 290;
    private const int MinimumReturnPercent = 60, MaximumReturnPercent = 170;

    internal sealed record WholeType(string Stem, int Width, int Height, IReadOnlyList<int> Values);
    internal sealed record WholeChoice(WholeType Type, int Tier);
    private sealed record WholeCandidate(WholeChoice Choice, int Value, double Weight);
    internal sealed record LeafChoice(string Identifier, bool Broken, int Value, double Weight);
    internal sealed record BoxPlan(List<WholeChoice> Whole, List<LeafChoice> Leaves, long Value);

    // Immutable native catalog facts, built once without consuming any random draw.
    internal sealed class Catalog
    {
        internal readonly IReadOnlyList<WholeType> WholeTypes;
        internal readonly LeafChoice[] LargeLeaves, SmallLeaves;
        internal readonly double[,] LargeWays, SmallWays;
        internal Catalog(IReadOnlyList<WholeType> wholeTypes, LeafChoice[] largeLeaves, LeafChoice[] smallLeaves)
        {
            WholeTypes = wholeTypes; LargeLeaves = largeLeaves; SmallLeaves = smallLeaves;
            if (largeLeaves.Length == 0 || Math.Abs(largeLeaves.Sum(choice => choice.Weight) - 1) > 0.000001 ||
                smallLeaves.Length == 0 || Math.Abs(smallLeaves.Sum(choice => choice.Weight) - 1) > 0.000001)
                throw new InvalidOperationException("江白子件权重未完整覆盖原有档位。");
            LargeWays = BuildLeafWays(largeLeaves, 3, LargePrice * MaximumReturnPercent / 100);
            SmallWays = BuildLeafWays(smallLeaves, 2, SmallPrice * MaximumReturnPercent / 100);
        }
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
        2 => 128, 3 => 98, 4 => 68, 5 => 6, _ => 0
    } : tier switch
    {
        1 => 125, 2 => 95, 3 => 65, 4 => 15, _ => 0
    };

    private static double[,] BuildLeafWays(LeafChoice[] choices, int maxCount, int maxValue)
    {
        var ways = new double[maxCount + 1, maxValue + 1];
        ways[0, 0] = 1;
        for (var count = 1; count <= maxCount; count++)
            for (var sum = count; sum <= maxValue; sum++)
                foreach (var choice in choices)
                    if (sum >= choice.Value)
                        ways[count, sum] += choice.Weight * ways[count - 1, sum - choice.Value];
        return ways;
    }

    private static int RollTargetValue(Random rng, int price)
    {
        const double low = 0.60, mode = 1.00, high = 1.70;
        var u = rng.NextDouble();
        var split = (mode - low) / (high - low);
        var ratio = u < split
            ? low + Math.Sqrt(u * (high - low) * (mode - low))
            : high - Math.Sqrt((1 - u) * (high - low) * (high - mode));
        return Math.Clamp((int)Math.Round(price * ratio),
            price * MinimumReturnPercent / 100, price * MaximumReturnPercent / 100);
    }

    private static List<LeafChoice> PlanLeaves(Random rng, LeafChoice[] choices,
        double[,] ways, int count, int targetValue)
    {
        if (count < 0 || count >= ways.GetLength(0) || targetValue < 0 ||
            targetValue >= ways.GetLength(1) || ways[count, targetValue] <= 0)
            throw new InvalidOperationException("江白子件金额没有可行组合。");
        var leaves = new List<LeafChoice>(count);
        var remaining = targetValue;
        for (var n = count; n > 0; n--)
        {
            var roll = rng.NextDouble() * ways[n, remaining];
            LeafChoice? selected = null;
            foreach (var choice in choices)
            {
                if (choice.Value > remaining) continue;
                var weight = choice.Weight * ways[n - 1, remaining - choice.Value];
                if (weight <= 0) continue;
                selected = choice;
                roll -= weight;
                if (roll <= 0) break;
            }
            if (selected == null)
                throw new InvalidOperationException("江白子件组合概率与回款目标不一致。");
            leaves.Add(selected);
            remaining -= selected.Value;
        }
        if (remaining != 0) throw new InvalidOperationException("江白子件组合未达到回款目标。");
        return leaves;
    }

    internal static BoxPlan? PlanBox(Random rng, bool large, Catalog catalog)
    {
        var price = large ? LargePrice : SmallPrice;
        var width = large ? 10 : 5;
        var slots = width * 3;
        var minimumValue = price * MinimumReturnPercent / 100;
        var maximumValue = price * MaximumReturnPercent / 100;
        var choices = large ? catalog.LargeLeaves : catalog.SmallLeaves;
        var ways = large ? catalog.LargeWays : catalog.SmallWays;
        var targetValue = RollTargetValue(rng, price);
        // Use the fewest leaves that can meet this target. A single whole part
        // plus at most three/two leaves fits either native inventory size.
        for (var count = 0; count < ways.GetLength(0); count++)
        {
            var candidates = new List<WholeCandidate>();
            double totalWeight = 0;
            foreach (var type in catalog.WholeTypes)
            {
                if (!((type.Width <= width && type.Height <= 3) ||
                    (type.Height <= width && type.Width <= 3)) ||
                    type.Width * type.Height + count > slots) continue;
                for (var tier = 1; tier <= type.Values.Count; tier++)
                {
                    var tierWeight = TierWeight(large, tier);
                    if (tierWeight == 0) continue;
                    var value = type.Values[tier - 1];
                    var missing = targetValue - value;
                    if (missing < 0 || missing >= ways.GetLength(1)) continue;
                    var weight = tierWeight / (300.0 * catalog.WholeTypes.Count) * ways[count, missing];
                    if (weight <= 0) continue;
                    candidates.Add(new WholeCandidate(new WholeChoice(type, tier), value, weight));
                    totalWeight += weight;
                }
            }
            if (candidates.Count == 0) continue;
            var roll = rng.NextDouble() * totalWeight;
            var selected = candidates[^1];
            foreach (var candidate in candidates)
            {
                roll -= candidate.Weight;
                if (roll > 0) continue;
                selected = candidate;
                break;
            }
            var leaves = PlanLeaves(rng, choices, ways, count, targetValue - selected.Value);
            var total = checked(selected.Value + leaves.Sum(leaf => leaf.Value));
            if (total != targetValue || total < minimumValue || total > maximumValue ||
                selected.Choice.Type.Width * selected.Choice.Type.Height + leaves.Count > slots)
                throw new InvalidOperationException("江白箱子计划未满足回款或容积边界。");
            return new BoxPlan(new List<WholeChoice> { selected.Choice }, leaves, total);
        }
        return null;
    }
}
