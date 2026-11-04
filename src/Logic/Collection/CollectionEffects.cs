using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace PCExpansion;

// Fixed catalog identifiers are ordinary inputs. No save, native object or
// presentation type is needed to decide which committed displays grant effects.
internal static class CollectionBenefits
{
    internal readonly struct Input
    {
        internal readonly string TypeId;
        internal readonly bool Owned, EverObtained, Intact, Displayed, Root;
        internal Input(string typeId, bool owned, bool everObtained, bool intact, bool displayed, bool root)
        { TypeId = typeId; Owned = owned; EverObtained = everObtained; Intact = intact; Displayed = displayed; Root = root; }
    }

    internal sealed class Snapshot : IEquatable<Snapshot>
    {
        internal Snapshot(IEnumerable<string> active)
        { ActiveTypeIds = Array.AsReadOnly(active.Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray()); }
        internal IReadOnlyList<string> ActiveTypeIds { get; }
        internal bool IsActive(string typeId) => ActiveTypeIds.Contains(typeId, StringComparer.Ordinal);
        private bool Active(string slug) => IsActive("pcrepair.collection." + slug);
        internal int StableMiningBonusPercent => Active("bridal_miku") ? 5 : 0;
        internal int MiningBonusPercent => Active("sponsor_4070") ? 3 : 0;
        internal int OverclockMiningBonusPercent => Active("tactical_690") ? 5 : 0;
        internal int RecyclingBonusPercentagePoints => Active("miku_plush") ? 25 : 0;
        internal int NewContractGrossBonusPercent => Active("e5_2666v3") ? 5 : 0;
        internal bool UnlockHighTierBareCaseRepair => Active("luoxi_toolbox");
        internal int CrimeEvidenceReductionPercent => Active("jiang_bai_hat") ? 50 : 0;
        internal int? CrimeDailyIncrementCap => Active("jiang_bai_hat") ? 10 : null;
        internal int CpuSaleBonusPercent => Active("ryzen_9800x3d") ? 20 : 0;
        internal int GpuSaleBonusPercent => Active("rtx6000_ada") ? 20 : 0;
        internal int PowerCapacityBonusPercent => Active("doctor_machine") ? 10 : 0;
        internal int CoolingCapacityBonusPercent => Active("doctor_machine") ? 10 : 0;
        internal int MaterialReturnChancePercent => Active("blue_fish") ? 10 : 0;
        internal bool WaiveCoinTradingFee => Active("limited_coin");
        internal int FoodBuyerBudgetBonusPercent => Active("fish_ornament") ? 50 : 0;
        public bool Equals(Snapshot? other) => other != null && ActiveTypeIds.SequenceEqual(other.ActiveTypeIds, StringComparer.Ordinal);
        public override bool Equals(object? other) => other is Snapshot value && Equals(value);
        public override int GetHashCode()
        {
            unchecked
            {
                var hash = 17;
                foreach (var id in ActiveTypeIds) hash = hash * 31 + StringComparer.Ordinal.GetHashCode(id);
                return hash;
            }
        }
    }

    internal static Snapshot Empty { get; } = new(Array.Empty<string>());
    internal static Snapshot Build(IEnumerable<Input> facts) => new(facts
        .Where(value => value.Owned && value.EverObtained && value.Intact && value.Displayed && value.Root)
        .Select(value => value.TypeId));
}

internal static class CollectionCrimeRules
{
    internal static bool IsSaleCrime(string id) => id == "FENCING" || id == "DRUG_TRAFFICKING" ||
        id == "WEAPON_TRAFFICKING" || id == "CARD_TRAFFICKING" || id == "CONTRABAND_TRAFFICKING";
    internal static int HalfPositive(int amount) => amount > 0 ? amount / 2 + amount % 2 : amount;
    internal static int CapDailyGrowth(int amount) => amount > 10 ? 10 : amount;
}

internal static class CollectionFoodRules
{
    internal static int Budget(int nativeBudget, bool active)
    {
        if (nativeBudget < 0) throw new ArgumentOutOfRangeException(nameof(nativeBudget));
        return active ? checked(nativeBudget + nativeBudget / 2) : nativeBudget;
    }
}

/// <summary>Increase only CPU/GPU shares of an already computed player-sale quote.</summary>
internal static class CollectionSalePricing
{
    internal static long Apply(long quote, long total, long cpu, long gpu, int cpuPercent, int gpuPercent)
    {
        if (quote < 0 || total < 0 || cpu < 0 || gpu < 0 || (BigInteger)cpu + gpu > total ||
            cpuPercent is not (0 or 20) || gpuPercent is not (0 or 20))
            throw new ArgumentException("收藏出售份额无效。");
        if (quote == 0 || total == 0 || cpuPercent == 0 && gpuPercent == 0) return quote;
        var numerator = (BigInteger)quote * ((BigInteger)cpu * cpuPercent + (BigInteger)gpu * gpuPercent);
        var denominator = (BigInteger)total * 100;
        var bonus = BigInteger.DivRem(numerator, denominator, out var remainder);
        // Match existing market-share additions: round the bonus, midpoint to even.
        if (remainder * 2 > denominator || remainder * 2 == denominator && !bonus.IsEven) bonus++;
        return checked(quote + (long)bonus);
    }
}
