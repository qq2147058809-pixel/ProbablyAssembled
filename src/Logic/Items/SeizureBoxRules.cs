using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace PCExpansion.Logic.Items;

/// <summary>Seeded seizure-box contents drawn from the standard component catalog.</summary>
internal static class SeizureBoxRules
{
    internal const int LargePrice = 1550, SmallPrice = 1150;

    internal sealed record WholeType(string Stem, int Width, int Height, IReadOnlyList<int> Values);
    internal sealed record WholeChoice(WholeType Type, int Tier);
    internal sealed record LeafChoice(string Identifier, bool Broken, int Value, double Weight);
    internal sealed record BoxPlan(List<WholeChoice> Whole, List<LeafChoice> Leaves, long Value);

    internal sealed class Catalog
    {
        internal readonly IReadOnlyList<WholeType> WholeTypes;
        internal readonly LeafChoice[] LargeLeaves, SmallLeaves;
        internal Catalog(IReadOnlyList<WholeType> wholeTypes, LeafChoice[] largeLeaves, LeafChoice[] smallLeaves)
        {
            WholeTypes = wholeTypes; LargeLeaves = largeLeaves; SmallLeaves = smallLeaves;
            if (largeLeaves.Length == 0 || Math.Abs(largeLeaves.Sum(choice => choice.Weight) - 1) > 0.000001 ||
                smallLeaves.Length == 0 || Math.Abs(smallLeaves.Sum(choice => choice.Weight) - 1) > 0.000001)
                throw new InvalidOperationException("江白子件权重未完整覆盖原有档位。");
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
        3 => 57, 4 => 40, 5 => 3, _ => 0
    } : tier switch
    {
        3 => 80, 4 => 20, _ => 0
    };

    internal static BoxPlan? PlanBox(Random rng, bool large, Catalog catalog)
    {
        if (catalog.WholeTypes.Count == 0) return null;
        var type = catalog.WholeTypes[rng.Next(0, catalog.WholeTypes.Count)];
        var tier = 3;
        var tierRoll = rng.Next(0, 100);
        while (tierRoll >= TierWeight(large, tier))
        {
            tierRoll -= TierWeight(large, tier);
            tier++;
        }

        var width = large ? 10 : 5;
        var leafCount = large ? 2 : 1;
        if (!((type.Width <= width && type.Height <= 3) ||
            (type.Height <= width && type.Width <= 3)) ||
            type.Width * type.Height + leafCount > width * 3) return null;

        var choices = large ? catalog.LargeLeaves : catalog.SmallLeaves;
        var leaves = new List<LeafChoice>(leafCount);
        long value = type.Values[tier - 1];
        for (var index = 0; index < leafCount; index++)
        {
            var roll = rng.NextDouble();
            var selected = choices[^1];
            foreach (var choice in choices)
            {
                roll -= choice.Weight;
                if (roll >= 0) continue;
                selected = choice;
                break;
            }
            leaves.Add(selected);
            value += selected.Value;
        }
        return new BoxPlan(new List<WholeChoice> { new WholeChoice(type, tier) }, leaves, value);
    }
}
