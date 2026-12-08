using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Benchmark;

namespace PCExpansion;

internal static class ProductionContractPlatforms
{
    private sealed record CpuStock(ComponentCatalog.Model Model, int Yield, int Owned, int Incoming)
    {
        internal int Inputs(int count) => (count * 100 + Yield - 1) / Yield;
    }

    private static IEnumerable<CpuStock> CpuOptions(int tier, int day, IReadOnlyDictionary<string,int> materials,
        IReadOnlyList<ProductionContractSupplyOrder> incoming)
    {
        var owner = ComponentCatalog.Find(ProductionContractRules.WholeId("cpu", tier))!.Owner;
        for (var t = tier; t <= 5; t++)
        foreach (var model in ComponentCatalog.ModelsFor(owner, t))
        {
            var id = model.Platform?.DieId ?? ProductionCatalog.UnliddedCpu(t);
            materials.TryGetValue(id, out var held);
            var coming = incoming.Where(row => row.ItemId == id && row.ArrivalDay <= (long)day + 15).Sum(row => row.Quantity);
            if (t == tier || ProductionCatalog.OpeningDay(t) <= day && held + coming > 0)
                yield return new(model, ProductionCatalog.Find(model.IntactId).BaseYieldPercent, held, coming);
        }
    }

    internal static void Loose(int tier, int quantity, int day, IReadOnlyDictionary<string,int> materials,
        IReadOnlyList<ProductionContractSupplyOrder> incoming, Dictionary<string,int> parts)
    {
        // One state per finished quantity. Round the total inputs for each SKU once,
        // including its held and booked dies. At most 11 models and 10 finished CPUs.
        var models = CpuOptions(tier, day, materials, incoming).ToArray();
        var take = new int[models.Length, quantity + 1];
        var scores = new (int Ordered, int Inputs, int Awaited, long Value)?[quantity + 1];
        scores[0] = (0, 0, 0, 0);
        for (var index = 0; index < models.Length; index++)
        {
            var cpu = models[index];
            var next = scores.ToArray();
            for (var done = 0; done < quantity; done++)
            {
                if (scores[done] is not { } prior) continue;
                for (var add = 1; add <= quantity - done; add++)
                {
                    var inputs = cpu.Inputs(add);
                    var shortage = Math.Max(0, inputs - cpu.Owned - cpu.Incoming);
                    if (shortage > 0 && cpu.Model.Tier != tier) break;
                    var score = (prior.Ordered + shortage, prior.Inputs + inputs,
                        prior.Awaited + Math.Max(0, inputs - cpu.Owned), prior.Value + add * cpu.Model.Value(false));
                    if (next[done + add] is { } best && best.CompareTo(score) <= 0) continue;
                    next[done + add] = score;
                    take[index, done + add] = add;
                }
            }
            scores = next;
        }
        for (var index = models.Length - 1; index >= 0 && quantity > 0; index--)
        {
            var count = take[index, quantity];
            if (count > 0) parts[models[index].Model.IntactId] = count;
            quantity -= count;
        }
    }

    private sealed record Choice(int Tier, ProductionContractItemFacts? Held, IReadOnlyDictionary<string,int>? Inputs, int Watts = 0);
    private sealed record Rig(ComponentCatalog.Model CpuModel, ComponentCatalog.Model BoardModel, Choice Processor, Choice Board, Choice Gpu, Choice Power);
    private sealed record PackagingOption(CpuStock Stock, ComponentCatalog.Model? NewBoard);

    // Each slot already owns its actual GPU, PSU and any held board. With at most three
    // machines, checking every compatible CPU assignment takes at most 11³ leaves.
    private static void PackageBatch(List<PackagingOption[]> slots, int minimumTier, Dictionary<string,int> parts)
    {
        if (slots.Count == 0) return;
        var chosen = new PackagingOption[slots.Count];
        var best = new PackagingOption[slots.Count];
        var counts = new Dictionary<CpuStock,int>();
        var bestScore = (Ordered: int.MaxValue, Inputs: int.MaxValue, Awaited: int.MaxValue, Price: long.MaxValue);
        Search(0, (0, 0, 0, 0));
        foreach (var option in best)
        {
            Add(option.Stock.Model.IntactId);
            if (option.NewBoard != null) Add(option.NewBoard.IntactId);
        }

        void Search(int slot, (int Ordered, int Inputs, int Awaited, long Price) score)
        {
            if (slot == slots.Count)
            {
                if (score.CompareTo(bestScore) >= 0) return;
                bestScore = score;
                chosen.CopyTo(best, 0);
                return;
            }
            foreach (var option in slots[slot])
            {
                var stock = option.Stock;
                counts.TryGetValue(stock, out var prior);
                var before = stock.Inputs(prior);
                var after = stock.Inputs(prior + 1);
                var supply = stock.Owned + stock.Incoming;
                if (stock.Model.Tier != minimumTier && after > supply) continue;
                var ordered = Math.Max(0, after - supply) - Math.Max(0, before - supply);
                var awaited = Math.Max(0, after - stock.Owned) - Math.Max(0, before - stock.Owned);
                chosen[slot] = option;
                counts[stock] = prior + 1;
                Search(slot + 1, (score.Ordered + ordered, score.Inputs + after - before, score.Awaited + awaited,
                    score.Price + stock.Model.Value(false) + (option.NewBoard?.Value(false) ?? 0)));
                counts[stock] = prior;
            }
        }
        void Add(string id) => parts[id] = parts.TryGetValue(id, out var count) ? count + 1 : 1;
    }

    internal static void Computers(IReadOnlyList<ProductionContractConfiguration.Component> components, int quantity, int day,
        List<ProductionContractItemFacts> available, IReadOnlyDictionary<string,int> materials,
        IReadOnlyList<ProductionContractSupplyOrder> incoming, Dictionary<string,int> parts)
    {
        var reference = components.ToLookup(c => c.Spec.Family);
        var cpu = reference["cpu"].First().Spec;
        var board = reference["motherboard"].First().Spec;
        var gpu = reference["gpu"].First();
        var rest = components.Where(c => c.Spec.Family is not ("cpu" or "motherboard" or "gpu" or "psu"))
            .OrderByDescending(c => c.Spec.MinimumStorageGB).ToArray();
        var peripheralTiers = rest.Where(c => c.Spec.Family != "case").Select(c => c.Spec.Tier).ToArray();
        var processors = CpuOptions(cpu.Tier, day, materials, incoming).ToDictionary(c => c.Model.IntactId);
        var powerRecipes = ProductionContractConfiguration.PowerOptions(day).ToArray();
        var boardOwner = ComponentCatalog.Find(ProductionContractRules.WholeId("motherboard", board.Tier))!.Owner;

        var provisional = new Dictionary<string,int>();
        var pending = new List<PackagingOption[]>();
        var buildableBoards = ComponentCatalog.ModelsFor(boardOwner, board.Tier).OrderBy(model => model.Value(false)).ToArray();
        for (var n = 0; n < quantity; n++)
        {
            var heldCpus = available.Where(f => ProductionContractRules.Matches(cpu, f) && ComponentCatalog.Find(f.ModelId) != null)
                .ToLookup(f => f.ModelId);
            var cpuModels = processors.Values.Select(c => c.Model).Concat(heldCpus.Select(g => ComponentCatalog.Find(g.Key)!.Model)).Distinct();
            var boards = available.Where(f => !f.AssembledBoard && ProductionContractRules.Matches(board, f) && ComponentCatalog.Find(f.ModelId) != null)
                .GroupBy(f => f.ModelId).Select(g => (Model: ComponentCatalog.Find(g.Key)!.Model, Held: (ProductionContractItemFacts?)g.First()))
                .Concat(buildableBoards.Select(model => (Model: model, Held: (ProductionContractItemFacts?)null))).ToArray();
            var graphics = available.Where(f => ProductionContractRules.Matches(gpu.Spec, f)).GroupBy(f => f.Tier)
                .Select(g => new Choice(g.Key, g.First(), null)).Append(new Choice(gpu.Spec.Tier, null, gpu.Parts)).ToArray();
            var heldPower = available.Where(f => f.Family == "psu" && !f.Computer && f.RecipeId.Length == 0 && f.WorkingWatts > 0)
                .OrderBy(f => f.WorkingWatts).ToArray();
            var powerByLoad = new Dictionary<(int Low, int High, int Watts), Choice?>();
            Rig? best = null;
            (int Missing, int Platforms, int Dies, int Attempts, int Waiting, long Price) bestScore = default;
            foreach (var processor in cpuModels)
            {
                var held = heldCpus[processor.IntactId].FirstOrDefault();
                provisional.TryGetValue(processor.IntactId, out var planned);
                int added = 0, missingDies = 0, waiting = 0;
                if (held == null)
                {
                    var stock = processors[processor.IntactId];
                    var used = stock.Inputs(planned);
                    added = stock.Inputs(planned + 1) - used;
                    waiting = Math.Max(0, added - Math.Max(0, stock.Owned - used));
                    missingDies = Math.Max(0, added - Math.Max(0, stock.Owned + stock.Incoming - used));
                    if (missingDies > 0 && processor.Tier != cpu.Tier) continue;
                }
                foreach (var mb in boards)
                foreach (var card in graphics)
                {
                    if (!ComponentCatalog.Compatible(mb.Model, processor)) continue;
                    var low = Math.Min(peripheralTiers.Min(), Math.Min(card.Tier, Math.Min(mb.Model.Tier, processor.Tier)));
                    var high = Math.Max(peripheralTiers.Max(), Math.Max(card.Tier, Math.Max(mb.Model.Tier, processor.Tier)));
                    if (high - low > 3) continue;
                    BenchmarkOperatingModel.TryRatios(processor.Tier, new[] { card.Tier }, 1, 1, new[] { 1 }, out var inverse, out _);
                    var watts = (int)Math.Round(1 / inverse);
                    var key = (low, high, watts);
                    if (!powerByLoad.TryGetValue(key, out var power))
                    {
                        var existing = heldPower.FirstOrDefault(f => f.Tier >= high - 3 && f.Tier <= low + 3 && f.WorkingWatts >= watts);
                        var recipe = powerRecipes.FirstOrDefault(p => p.Tier >= high - 3 && p.Tier <= low + 3 && p.Watts >= watts);
                        power = existing != null ? new(existing.Tier, existing, null, existing.WorkingWatts) :
                            recipe.Parts != null ? new(recipe.Tier, null, recipe.Parts, recipe.Watts) : null;
                        powerByLoad.Add(key, power);
                    }
                    if (power == null) continue;
                    var platforms = (held == null ? 1 : 0) + (mb.Held == null ? 1 : 0);
                    var score = (platforms + (card.Held == null ? 1 : 0) + (power.Held == null ? 1 : 0),
                        platforms, missingDies, added, waiting, processor.Value(false) + mb.Model.Value(false));
                    if (best != null && bestScore.CompareTo(score) <= 0) continue;
                    bestScore = score;
                    best = new(processor, mb.Model, Bare(processor, held), Bare(mb.Model, mb.Held), card, power);
                }
            }
            var rig = best ?? throw new InvalidOperationException("No buildable procurement platform.");
            var chosen = new[] { rig.Processor, rig.Board, rig.Gpu, rig.Power };
            if (rig.Processor.Held == null)
            {
                var id = rig.CpuModel.IntactId;
                provisional[id] = provisional.TryGetValue(id, out var count) ? count + 1 : 1;
            }
            else Consume(rig.Processor);
            if (rig.Board.Held != null || rig.Processor.Held != null) Consume(rig.Board);
            Consume(rig.Gpu);
            Consume(rig.Power);
            var lowestOther = Math.Min(rig.Board.Tier, Math.Min(rig.Gpu.Tier, rig.Power.Tier));
            var highestOther = Math.Max(rig.Board.Tier, Math.Max(rig.Gpu.Tier, rig.Power.Tier));
            var min = Math.Min(peripheralTiers.Min(), chosen.Min(x => x.Tier));
            var max = Math.Max(peripheralTiers.Max(), chosen.Max(x => x.Tier));
            foreach (var component in rest)
            {
                // The delivery predicate needs an intact fan and cooler. The reference
                // quote may use a higher tier for its market price adjustment.
                var candidates = available.Where(f => (component.Spec.Family is "fan" or "cooler" or "case"
                        ? f.Family == component.Spec.Family && !f.Computer && f.RecipeId.Length == 0
                        : ProductionContractRules.Matches(component.Spec, f)) &&
                    (component.Spec.Family == "case" || f.Tier >= max - 3 && f.Tier <= min + 3));
                if (component.Spec.Family == "ram" && component.Count > 1)
                {
                    var tier = candidates.GroupBy(f => f.Tier).Where(g => g.Count() >= component.Count)
                        .OrderBy(g => g.Key).Select(g => g.Key).DefaultIfEmpty(component.Spec.Tier).First();
                    candidates = candidates.Where(f => f.Tier == tier);
                }
                var held = candidates.OrderBy(f => f.Tier).Take(component.Count).ToArray();
                foreach (var item in held)
                {
                    available.Remove(item);
                    if (component.Spec.Family != "case") { min = Math.Min(min, item.Tier); max = Math.Max(max, item.Tier); }
                }
                for (var more = held.Length; more < component.Count; more++) Add(component.Parts);
                if (component.Spec.Family != "case")
                {
                    foreach (var item in held) IncludeTier(item.Tier);
                    if (held.Length < component.Count) IncludeTier(component.Spec.Tier);
                }
            }
            if (rig.Processor.Held == null)
            {
                var options = new List<PackagingOption>();
                foreach (var stock in processors.Values)
                {
                    var tier = stock.Model.Tier;
                    if (tier < highestOther - 3 || tier > lowestOther + 3) continue;
                    var partner = rig.Board.Held == null ? buildableBoards.FirstOrDefault(m => ComponentCatalog.Compatible(m, stock.Model)) : rig.BoardModel;
                    if (partner == null || !ComponentCatalog.Compatible(partner, stock.Model)) continue;
                    BenchmarkOperatingModel.TryRatios(tier, new[] { rig.Gpu.Tier }, rig.Power.Watts, 1, new[] { 1 }, out var power, out _);
                    if (power >= 1) options.Add(new(stock, rig.Board.Held == null ? partner : null));
                }
                pending.Add(options.ToArray());
            }
            void IncludeTier(int tier)
            {
                lowestOther = Math.Min(lowestOther, tier);
                highestOther = Math.Max(highestOther, tier);
            }
        }
        PackageBatch(pending, cpu.Tier, parts);

        static Choice Bare(ComponentCatalog.Model model, ProductionContractItemFacts? held) =>
            new(model.Tier, held, held == null ? new Dictionary<string,int> { [model.IntactId] = 1 } : null);
        void Consume(Choice choice)
        {
            if (choice.Held != null) available.Remove(choice.Held);
            else Add(choice.Inputs!);
        }
        void Add(IReadOnlyDictionary<string,int> materialsNeeded)
        {
            foreach (var entry in materialsNeeded)
                parts[entry.Key] = parts.TryGetValue(entry.Key, out var old) ? old + entry.Value : entry.Value;
        }
    }
}
