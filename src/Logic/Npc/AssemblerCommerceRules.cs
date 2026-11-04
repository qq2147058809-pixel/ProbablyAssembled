using System;
using System.Collections.Generic;

namespace PCExpansion.Logic.Npc;

/// <summary>Assembler calendar, purchase decisions and fresh stock rolls without native item access.</summary>
internal static class AssemblerCommerceRules
{
    internal static bool IsScheduledDay(int day) => day >= 5 && day % 7 == 5;
    internal static int Budget(long fullT3Value)
    {
        var completeMachinePrice = (long)Math.Round(fullT3Value * 1.20);
        return checked((int)(completeMachinePrice * 2));
    }
    internal readonly struct CaseFacts
    {
        internal readonly string? Label;
        internal readonly int Tier;
        internal readonly bool Broken, HighTierPart, BrokenPart;
        internal CaseFacts(string? label, int tier, bool broken, bool highTierPart, bool brokenPart)
        { Label = label; Tier = tier; Broken = broken; HighTierPart = highTierPart; BrokenPart = brokenPart; }
    }
    internal static string? CaseRefusal(CaseFacts facts, bool allowBottleneck = false)
    {
        if (facts.Label == "刀把机" && !allowBottleneck) return "刀把机";
        if (facts.HighTierPart) return "高阶配件";
        if (facts.Broken) return "不收购破损机箱货箱";
        if (facts.Tier is < 1 or > 3) return "机箱超过收购 T 度范围";
        if (facts.Label != "整机" && facts.Label != "性价比机器" && !(allowBottleneck && facts.Label == "刀把机"))
            return "缺少配件或 T 度搭配不合规";
        if (facts.BrokenPart) return "整机含有损坏配件";
        return null;
    }
    internal static string? ComponentRefusal(bool broken, bool highTierConfiguration, bool allowHighTier = false)
    {
        if (!allowHighTier && highTierConfiguration) return "高阶配件";
        return broken ? "散件只收完好电脑配件" : null;
    }
    internal static List<string> LowerStock(Random random, IReadOnlyList<string> availableStems)
    {
        var plan = new List<string> {
            "pcrepair.computer_case_t" + random.Next(1, 4) + "_broken",
            "pcrepair.computer_case_t" + random.Next(1, 4)
        };
        var available = new List<string>(availableStems);
        for (var i = available.Count - 1; i > 0; i--)
        {
            var j = random.Next(i + 1);
            (available[i], available[j]) = (available[j], available[i]);
        }
        if (available.Count < 4) throw new InvalidOperationException("下层整件供货候选不足。");
        var count = random.Next(3, 5);
        for (var i = 0; i < count; i++)
            plan.Add("pcrepair." + available[i] + "_t" + random.Next(1, 4) + "_broken");
        return plan;
    }
    internal static List<string> PhoneStock(Random random, int tierCount) => new() {
        "pcrepair.computer_case_t" + random.Next(1, 4) + "_broken",
        "pcrepair.computer_case_t" + random.Next(1, 4) + "_broken",
        "pcrepair.computer_case_t" + random.Next(1, tierCount + 1)
    };
}
