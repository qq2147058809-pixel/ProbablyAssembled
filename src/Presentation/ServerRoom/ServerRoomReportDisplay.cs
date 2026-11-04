using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

// Recorded report values, not a second economy calculation.
internal static class ServerRoomReportDisplay
{
    internal sealed class Card
    {
        internal string Title = "";
        internal string[] Headers = Array.Empty<string>(), Values = Array.Empty<string>();
        internal ServerRoomBrowserPalette.Tone Tone = ServerRoomBrowserPalette.Tone.Ink;
        internal bool Metric;
    }
    internal static float ValueWidth(Card card) =>
        (930f - (card.Metric ? 24 * card.Values.Length : 24) - (card.Values.Length - 1) * 12) / Math.Max(1, card.Values.Length);

    internal sealed class Amounts
    {
        internal decimal InvestmentCash { get; }
        internal decimal MaintenanceCash { get; }
        internal decimal MaintenanceMaterials { get; }
        internal decimal ElectricityCash { get; }
        internal decimal BuyCash { get; }
        internal decimal MiningSaleCash { get; }
        internal decimal TradingSaleCash { get; }
        internal decimal TradingRealized { get; }
        internal decimal LeaseAdvanceCash { get; }
        internal decimal RentEarned { get; }
        internal decimal LeaseFeesEarned { get; }
        internal decimal LeaseRoundingEarned { get; }
        internal decimal TradingFees { get; }
        internal IReadOnlyList<decimal> ProducedCoins { get; }
        internal IReadOnlyList<decimal> PoolFees { get; }
        internal IReadOnlyList<decimal> BoughtMicro { get; }
        internal IReadOnlyList<decimal> SoldBoughtMicro { get; }
        internal IReadOnlyList<decimal> SoldMinedMicro { get; }
        internal Amounts(
            decimal investmentCash,
            decimal maintenanceCash,
            decimal maintenanceMaterials,
            decimal electricityCash,
            decimal buyCash,
            decimal miningSaleCash,
            decimal tradingSaleCash,
            decimal tradingRealized,
            decimal leaseAdvanceCash,
            decimal rentEarned,
            decimal leaseFeesEarned,
            decimal leaseRoundingEarned,
            decimal tradingFees,
            IEnumerable<decimal> producedCoins,
            IEnumerable<decimal> poolFees,
            IEnumerable<decimal> boughtMicro,
            IEnumerable<decimal> soldBoughtMicro,
            IEnumerable<decimal> soldMinedMicro)
        {
            InvestmentCash = investmentCash;
            MaintenanceCash = maintenanceCash;
            MaintenanceMaterials = maintenanceMaterials;
            ElectricityCash = electricityCash;
            BuyCash = buyCash;
            MiningSaleCash = miningSaleCash;
            TradingSaleCash = tradingSaleCash;
            TradingRealized = tradingRealized;
            LeaseAdvanceCash = leaseAdvanceCash;
            RentEarned = rentEarned;
            LeaseFeesEarned = leaseFeesEarned;
            LeaseRoundingEarned = leaseRoundingEarned;
            TradingFees = tradingFees;
            ProducedCoins = Array.AsReadOnly(producedCoins.ToArray());
            PoolFees = Array.AsReadOnly(poolFees.ToArray());
            BoughtMicro = Array.AsReadOnly(boughtMicro.ToArray());
            SoldBoughtMicro = Array.AsReadOnly(soldBoughtMicro.ToArray());
            SoldMinedMicro = Array.AsReadOnly(soldMinedMicro.ToArray());
        }
        internal decimal CashDelta => LeaseAdvanceCash + MiningSaleCash + TradingSaleCash -
            InvestmentCash - MaintenanceCash - ElectricityCash - BuyCash;
        internal static Amounts Sum(IEnumerable<Amounts> entries)
        {
            var values = entries.ToArray();
            return new Amounts(
                investmentCash: values.Sum(value => value.InvestmentCash),
                maintenanceCash: values.Sum(value => value.MaintenanceCash),
                maintenanceMaterials: values.Sum(value => value.MaintenanceMaterials),
                electricityCash: values.Sum(value => value.ElectricityCash),
                buyCash: values.Sum(value => value.BuyCash),
                miningSaleCash: values.Sum(value => value.MiningSaleCash),
                tradingSaleCash: values.Sum(value => value.TradingSaleCash),
                tradingRealized: values.Sum(value => value.TradingRealized),
                leaseAdvanceCash: values.Sum(value => value.LeaseAdvanceCash),
                rentEarned: values.Sum(value => value.RentEarned),
                leaseFeesEarned: values.Sum(value => value.LeaseFeesEarned),
                leaseRoundingEarned: values.Sum(value => value.LeaseRoundingEarned),
                tradingFees: values.Sum(value => value.TradingFees),
                producedCoins: Enumerable.Range(0, 5).Select(index => values.Sum(value => value.ProducedCoins[index])),
                poolFees: Enumerable.Range(0, 5).Select(index => values.Sum(value => value.PoolFees[index])),
                boughtMicro: Enumerable.Range(0, 5).Select(index => values.Sum(value => value.BoughtMicro[index])),
                soldBoughtMicro: Enumerable.Range(0, 5).Select(index => values.Sum(value => value.SoldBoughtMicro[index])),
                soldMinedMicro: Enumerable.Range(0, 5).Select(index => values.Sum(value => value.SoldMinedMicro[index])));
        }
    }
    internal sealed class Day
    {
        internal int Date { get; }
        internal Amounts Amount { get; }
        internal Day(int date, Amounts amount) { Date = date; Amount = amount; }
    }
    internal sealed class LedgerSelection
    {
        internal Amounts Amount { get; }
        internal IReadOnlyList<int> Dates { get; }
        internal int DayIndex { get; }
        internal int? SelectedDay { get; }
        internal LedgerSelection(Amounts amount, IEnumerable<int> dates, int index, int? selected)
        { Amount = amount; Dates = Array.AsReadOnly(dates.ToArray()); DayIndex = index; SelectedDay = selected; }
    }
    internal static LedgerSelection SelectLedger(IEnumerable<Day> source, Amounts total, int window, int today, int dayIndex)
    {
        var days = source.OrderByDescending(day => day.Date).ToArray();
        dayIndex = Math.Clamp(dayIndex, 0, Math.Max(0, days.Length - 1));
        var selected = days.Length == 0 ? (int?)null : days[dayIndex].Date;
        var entries = days.Where(day => window switch {
            0 => true, 1 => day.Date == today, 2 => day.Date >= today - 6,
            3 => day.Date >= today - 29, _ => selected == day.Date }).ToArray();
        return new LedgerSelection(window == 0 ? total : Amounts.Sum(entries.Select(day => day.Amount)),
            entries.Select(day => day.Date), dayIndex, selected);
    }
    // Unity/TMP supplies measured heights. Packing itself needs no native objects.
    internal static List<List<int>> Pages(IReadOnlyList<float> heights, float areaHeight, int capacity)
    {
        var pages = new List<List<int>> { new() }; var used = 0f;
        for (var index = 0; index < heights.Count; index++)
        {
            var height = heights[index];
            if (pages[^1].Count > 0 && (used + height > areaHeight + .1f || pages[^1].Count >= capacity))
            { pages.Add(new()); used = 0; }
            pages[^1].Add(index); used += height + 6;
        }
        return pages;
    }
}
