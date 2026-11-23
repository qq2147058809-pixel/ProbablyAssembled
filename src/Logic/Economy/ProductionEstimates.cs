using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

// Standard-sale forecast: defective products and contract bonuses count as zero,
// matching the approved reference examples. It never treats an estimate as income.
internal static class ProductionEstimates
{
    internal sealed class Preview
    {
        internal int Cycles, YieldPercent, ExpectedGood;
        internal long TotalCost, Electricity, Profit, BreakEven;
        internal decimal ExactProfit;
        internal bool CanAdvance, NoGood;
    }
    internal static Preview Batch(ProductionRecipe recipe, int count, int workPoints, int quality, int electricityPerCycle) =>
        Batch(recipe, count, workPoints, quality, electricityPerCycle, 0, 0);
    internal static Preview Batch(ProductionRecipe recipe, int count, int workPoints, int quality, int electricityPerCycle,
        long contractUnitPrice, int contractQuantity)
    {
        if (count < 1 || count > recipe.BatchLimit || electricityPerCycle < 0) throw new ArgumentOutOfRangeException(nameof(count));
        var percent = ProductionProgress.Yield(recipe.BaseYieldPercent, quality);
        var result = new Preview { YieldPercent = percent, ExpectedGood = ProductionProgress.Expected(count, percent),
            CanAdvance = workPoints > 0, NoGood = percent == 0 };
        if (!result.CanAdvance) return result;
        result.Cycles = checked((ProductionProgress.Required(recipe, count) + workPoints - 1) / workPoints);
        result.Electricity = checked((long)result.Cycles * electricityPerCycle);
        result.TotalCost = checked(recipe.UnitCost * count + result.Electricity);
        var good = count * (decimal)percent / 100;
        var contracted = ExpectedCovered(count, percent, Math.Min(count, Math.Max(0, contractQuantity)));
        result.ExactProfit = (good - contracted) * recipe.PerfectValue + contracted * contractUnitPrice - result.TotalCost;
        result.Profit = checked((long)decimal.Ceiling(result.ExactProfit));
        if (percent > 0) result.BreakEven = checked((long)decimal.Ceiling(result.TotalCost * 100m / (count * percent)));
        return result;
    }
    // A quota is spent only on actual good output. E[min(G,quota)] handles
    // a nearly-complete contract without promising more premium units than remain.
    internal static decimal ExpectedCovered(int count, int percent, int quota)
    {
        if (quota <= 0 || percent <= 0) return 0;
        if (percent >= 100) return Math.Min(count, quota);
        var p = percent / 100m; var q = 1 - p; var result = 0m; var choose = 1;
        for (var good = 0; good <= count; good++)
        {
            var probability = (decimal)choose;
            for (var i = 0; i < good; i++) probability *= p;
            for (var i = good; i < count; i++) probability *= q;
            result += Math.Min(good, quota) * probability;
            if (good < count) choose = choose * (count - good) / (good + 1);
        }
        return result;
    }
    internal sealed class OpeningPeriod
    {
        internal int Produced, ActiveNights;
        internal decimal ExactProfit;
        internal long DailyProfit => checked((long)decimal.Ceiling(ExactProfit / 28));
    }
    // Reference D0-D27 after this recipe is unlocked: zero inventory, two real
    // supplier calendars, consumed-input cost, disconnected mains on idle nights.
    internal static OpeningPeriod First28Days(ProductionRecipe recipe, int electricityPerCycle)
    {
        var needs = recipe.Materials.Select(pair => (Id: pair.Key, Amount: pair.Value)).ToList();
        if (recipe.MetalPoints > 0) needs.Insert(0, ("metal_ingot", recipe.MetalPoints));
        var stock = needs.ToDictionary(pair => pair.Id, _ => 0, StringComparer.Ordinal);
        var next = needs.ToDictionary(pair => pair.Id, _ => 0, StringComparer.Ordinal);
        var pending = new Dictionary<ProductionSupplyChannel, (string Id, int Due)>();
        var dieNext = 0; var runningCount = 0; var remaining = 0;
        var result = new OpeningPeriod();
        for (var day = 0; day < 28; day++)
        {
            foreach (var delivery in pending.Where(pair => pair.Value.Due == day).ToArray())
            {
                var supply = ProductionCatalog.Supply(delivery.Value.Id);
                stock[supply.ItemId] += supply.MaximumQuantity * (supply.ItemId == "metal_ingot" && recipe.MetalPoints > 0 ? 100 : 1);
                if (supply.Channel == ProductionSupplyChannel.Materials) next[supply.ItemId] = day + supply.ReorderDays;
                pending.Remove(delivery.Key);
            }
            foreach (var channel in new[] { ProductionSupplyChannel.Materials, ProductionSupplyChannel.Dies })
            {
                if (pending.ContainsKey(channel) || channel == ProductionSupplyChannel.Dies && day < dieNext) continue;
                var choices = needs.Where(need => ProductionCatalog.Supply(need.Id).Channel == channel && day >= next[need.Id])
                    .OrderBy(need => stock[need.Id] / need.Amount).ToArray();
                if (choices.Length == 0) continue;
                pending.Add(channel, (choices[0].Id, day + 2));
                if (channel == ProductionSupplyChannel.Dies) dieNext = day + ProductionCatalog.Supply(choices[0].Id).ReorderDays;
            }
            if (remaining == 0)
            {
                var target = Math.Min(recipe.BatchLimit, Math.Max(1, 100 / recipe.WorkPoints));
                runningCount = Math.Min(target, needs.Min(need => stock[need.Id] / need.Amount));
                if (runningCount == 0) continue;
                var preview = Batch(recipe, runningCount, 100, 0, electricityPerCycle);
                if (day + preview.Cycles > 28 || preview.ExactProfit <= 0) { runningCount = 0; continue; }
                foreach (var need in needs) stock[need.Id] -= need.Amount * runningCount;
                remaining = ProductionProgress.Required(recipe, runningCount);
                result.ExactProfit -= recipe.UnitCost * runningCount;
            }
            remaining = Math.Max(0, remaining - 100); result.ActiveNights++; result.ExactProfit -= electricityPerCycle;
            if (remaining == 0)
            {
                result.Produced += runningCount;
                result.ExactProfit += runningCount * (decimal)recipe.PerfectValue * recipe.BaseYieldPercent / 100;
            }
        }
        return result;
    }
}