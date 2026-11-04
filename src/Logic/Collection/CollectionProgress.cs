using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Collection;

namespace PCExpansion;

/// <summary>Save-local acquisition receipts. Randomness is fixed by a durable opportunity, never by opening UI.</summary>
internal static class CollectionProgress
{
    internal sealed class Document
    {
        public Dictionary<string, string> Data { get; set; } = new(StringComparer.Ordinal);
        public Dictionary<int, Box> Boxes { get; set; } = new();
        public Dictionary<string, int> Attempts { get; set; } = new(StringComparer.Ordinal);
        public HashSet<int> Repaired { get; set; } = new();
        public HashSet<int> SoldComputers { get; set; } = new();
        public HashSet<int> MiningDays { get; set; } = new();
        public HashSet<int> DoctorDays { get; set; } = new();
        public HashSet<int> Coins { get; set; } = new();
        public HashSet<string> ScavengeReceipts { get; set; } = new(StringComparer.Ordinal);
        public Dictionary<string, int> FoodVisits { get; set; } = new(StringComparer.Ordinal);
        public bool BareCaseT3Repaired { get; set; }
        public int ScavengeDay { get; set; } = -1;
        public int ScavengeCount { get; set; }
    }
    internal sealed class Box
    {
        public int Tier { get; set; }
        public int Day { get; set; }
        public string Reward { get; set; } = "";
        public bool Opened { get; set; }
    }
    internal const string Prefix = "pcrepair.collection.";
    private static readonly string[] randomSlugs = { "tactical_690", "e5_2666v3", "ryzen_9800x3d", "rtx6000_ada", "bridal_miku" };
    internal static int PityMaximum(string slug) => slug switch
    {
        "tactical_690" or "e5_2666v3" => 10,
        "ryzen_9800x3d" or "rtx6000_ada" => 8,
        "bridal_miku" => 12,
        _ => 0
    };
    internal static string Type(string slug) => slug.StartsWith(Prefix, StringComparison.Ordinal) ? slug : Prefix + slug;
    internal static bool Has(CollectionLedger.Document ledger, string slug) => ledger.Entries.Any(e => e.TypeId == Type(slug));
    internal static bool Ever(CollectionLedger.Document ledger, string slug) => ledger.Entries.Any(e => e.TypeId == Type(slug) && e.EverObtained);

    internal static Document Clone(Document value) => new()
    {
        Data = new(value.Data, StringComparer.Ordinal),
        Boxes = value.Boxes.ToDictionary(p => p.Key, p => new Box { Tier = p.Value.Tier, Day = p.Value.Day, Reward = p.Value.Reward, Opened = p.Value.Opened }),
        Attempts = new(value.Attempts, StringComparer.Ordinal), Repaired = new(value.Repaired), SoldComputers = new(value.SoldComputers),
        MiningDays = new(value.MiningDays), DoctorDays = new(value.DoctorDays), Coins = new(value.Coins),
        ScavengeReceipts = new(value.ScavengeReceipts, StringComparer.Ordinal), FoodVisits = new(value.FoodVisits, StringComparer.Ordinal),
        BareCaseT3Repaired = value.BareCaseT3Repaired, ScavengeDay = value.ScavengeDay, ScavengeCount = value.ScavengeCount
    };
    internal static void ValidateStructure(Document p)
    {
        if (p == null || p.Data == null || p.Boxes == null || p.Attempts == null || p.Repaired == null ||
            p.SoldComputers == null || p.MiningDays == null || p.DoctorDays == null || p.Coins == null || p.FoodVisits == null || p.ScavengeReceipts == null ||
            p.ScavengeDay < -1 || p.ScavengeCount < 0 || p.ScavengeCount > 3 || p.ScavengeDay == -1 && p.ScavengeCount != 0)
            throw new InvalidOperationException("收藏获取进度无效。");
        if (p.ScavengeReceipts.Any(v => !Guid.TryParseExact(v, "N", out var id) || id == Guid.Empty)) throw new InvalidOperationException("拾荒凭据无效。");
        foreach (var field in p.Data)
        {
            if (!(field.Key.StartsWith("quests.", StringComparison.Ordinal) || field.Key.StartsWith("shops.", StringComparison.Ordinal)) ||
                string.IsNullOrWhiteSpace(field.Value)) throw new InvalidOperationException("收藏节点命名或记录无效。");
        }
        foreach (var pair in p.Boxes)
            if (pair.Key < 0 || pair.Value == null || pair.Value.Tier is not (4 or 5) || pair.Value.Day < 0 ||
                pair.Value.Reward == null || pair.Value.Reward.Length != 0 &&
                !(pair.Value.Tier == 4 ? pair.Value.Reward == "ryzen_9800x3d" : pair.Value.Reward is "rtx6000_ada" or "bridal_miku"))
                throw new InvalidOperationException("盲盒首次取得凭据无效。");
        foreach (var pair in p.Attempts)
            if (!randomSlugs.Contains(pair.Key) || pair.Value < 0 || pair.Value > PityMaximum(pair.Key))
                throw new InvalidOperationException("收藏保底计数无效。");
        if (p.Repaired.Any(v => v < 0) || p.SoldComputers.Any(v => v < 0) || p.MiningDays.Any(v => v < 0) ||
            p.DoctorDays.Any(v => !p.MiningDays.Contains(v)) || p.Coins.Any(v => v is < 0 or > 4) ||
            p.FoodVisits.Any(v => string.IsNullOrWhiteSpace(v.Key) || v.Value < 0))
            throw new InvalidOperationException("收藏经营事实无效。");
    }

    // Independent hash per source and slug; a failed publication/reload retries
    // this decision instead of consuming another RNG draw or pity opportunity.
    private static bool Attempt(CollectionLedger.Document ledger, string slug, string source, string seed, int chance, int pity)
    {
        var alreadyReserved = Has(ledger, slug);
        var progress = ledger.Progress;
        progress.Attempts.TryGetValue(slug, out var count);
        var reserve = CollectionEarningRules.Attempt(alreadyReserved, count, seed, source, new CollectionChance(slug, chance, pity));
        if (alreadyReserved) return false;
        progress.Attempts[slug] = checked(count + 1);
        if (!reserve) return false;
        var reserved = CollectionLedger.Reserve(ledger, Type(slug), source, slug == "tactical_690" ? "broken" : "intact");
        ledger.Entries = reserved.Entries;
        return true;
    }
    internal static void AcquireBox(CollectionLedger.Document ledger, int id, int tier, int day, string seed)
    {
        if (tier is not (4 or 5) || ledger.Progress.Boxes.ContainsKey(id)) return;
        var receipt = new Box { Tier = tier, Day = day };
        var source = "box:" + id;
        // Test RTX6000 ownership before the attempt, so the same box cannot
        // unlock and roll the bridal phase in a single operation.
        var opportunity = CollectionEarningRules.Box(tier, day, Ever(ledger, "rtx6000_ada"));
        if (opportunity.Slug.Length != 0 && Attempt(ledger, opportunity.Slug, source, seed, opportunity.Percent, opportunity.Pity))
            receipt.Reward = opportunity.Slug;
        ledger.Progress.Boxes.Add(id, receipt);
    }
    internal static void Scavenge(CollectionLedger.Document ledger, int day, string seed)
    {
        var p = ledger.Progress;
        if (p.ScavengeDay != day) { p.ScavengeDay = day; p.ScavengeCount = 0; }
        if (!CollectionEarningRules.CanScavenge(p.ScavengeCount)) return;
        var source = "scavenge:" + day + ":" + ++p.ScavengeCount;
        if (CollectionEarningRules.ScavengingEligible("tactical_690", day)) Attempt(ledger, "tactical_690", source + ":690", seed, 10, 10);
        if (CollectionEarningRules.ScavengingEligible("e5_2666v3", day)) Attempt(ledger, "e5_2666v3", source + ":e5", seed, 10, 10);
    }
}
