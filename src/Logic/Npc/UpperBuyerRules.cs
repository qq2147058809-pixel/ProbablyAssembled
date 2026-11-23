using System;
using System.Collections.Generic;

namespace PCExpansion.Logic.Npc;

/// <summary>Upper buyer decisions from current goods facts, without native item or session access.</summary>
internal static class UpperBuyerRules
{
    internal static int Budget(long maximumMachineValue) =>
        checked((int)Math.Ceiling(maximumMachineValue * 1.25 * 1.15 * 2.0));

    internal static bool AllowsComponent(bool broken, int configurationTier) =>
        !broken && configurationTier >= 3;

    internal readonly struct CaseFacts
    {
        internal readonly string? Label;
        internal readonly bool BodyBroken, BrokenPart, LowTierPart;
        internal readonly int HighestPartTier;
        internal CaseFacts(string? label, bool bodyBroken, bool brokenPart, bool lowTierPart, int highestPartTier)
        {
            Label = label; BodyBroken = bodyBroken; BrokenPart = brokenPart;
            LowTierPart = lowTierPart; HighestPartTier = highestPartTier;
        }
    }

    // Outer case tier is intentionally absent: qualification concerns its actual internal parts.
    internal static bool AllowsCase(CaseFacts facts) =>
        (facts.Label is "整机" or "刀把机" or "性价比机器") &&
        !facts.BodyBroken && !facts.BrokenPart && !facts.LowTierPart;

    // Showcase attraction additionally needs a T4/T5 internal part; all-T3 builds remain purchasable.
    internal static bool Showcase(CaseFacts facts) =>
        AllowsCase(facts) && facts.HighestPartTier >= 4;

    internal static List<string> Stock(Random random) => new() {
        "pcrepair.computer_case_t" + random.Next(4, 6) + "_broken"
    };
}
