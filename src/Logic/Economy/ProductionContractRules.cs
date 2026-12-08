using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

internal static class ProductionContractRules
{
    internal static long Up(long amount, int percent) => checked((amount * percent + 99) / 100);
    internal static int SizeIndex(int roll) => roll is >= 0 and < 100 ? roll < 50 ? 0 : roll < 85 ? 1 : 2 : throw new ArgumentOutOfRangeException(nameof(roll));
    internal static int Quantity(ProductionContractSpec spec, int size) => size is < 0 or > 2 ? throw new ArgumentOutOfRangeException(nameof(size)) :
        spec.Kind == ProductionContractKind.Computer || (spec.Kind == ProductionContractKind.Whole && spec.Tier >= 4) ? size + 1 :
        spec.Kind == ProductionContractKind.Part && ProductionCatalog.Find(spec.RecipeId).PerfectValue < 100 ? new[] { 12, 24, 36 }[size] : new[] { 3, 6, 10 }[size];
    internal static long Bonus(ProductionContractKind kind, int quantity, long unit) => Up(checked(quantity * unit), kind == ProductionContractKind.Whole ? 12 : 15);
    internal static int Ram(int tier) => new[] { 8, 16, 32, 48, 64 }[tier - 1];
    internal static int Storage(int tier) => new[] { 256, 512, 1024, 2048, 4096 }[tier - 1];
    internal static int Vram(int tier) => new[] { 8, 8, 12, 16, 32 }[tier - 1];
    internal static string WholeId(string family, int tier) => "pcrepair." + (family switch {
        "case" => "computer_case", "cpu" => "component_cpu", "motherboard" => "component_motherboard", "ssd" => "component_hdd", _ => "component_" + family }) + "_t" + tier;
    internal static bool Matches(ProductionContractSpec spec, ProductionContractItemFacts item)
    {
        if (!item.Eligible || !item.Intact || !item.Complete) return false;
        if (spec.Kind == ProductionContractKind.Part) return !item.Computer && item.RecipeId == spec.RecipeId;
        if (spec.Kind == ProductionContractKind.Whole)
            return !item.Computer && item.RecipeId.Length == 0 && item.Family == spec.Family && item.Tier >= spec.Tier &&
                item.RamGB >= spec.MinimumRamGB && item.StorageGB >= spec.MinimumStorageGB && item.VramGB >= spec.MinimumVramGB;
        return item.Computer && item.PowerSufficient && item.CpuTier >= spec.CpuTier && item.RamGB >= spec.MinimumRamGB && item.StorageGB >= spec.MinimumStorageGB &&
            (spec.GpuTier == 0 || item.Components.Any(x => x.Family == "gpu" && x.Intact && x.Tier >= spec.GpuTier && x.VramGB >= spec.MinimumVramGB));
    }
    internal static IReadOnlyList<ProductionContractSpec> Targets(int day, ProductionContractChannel channel)
    {
        var result = new List<ProductionContractSpec>();
        if (channel == ProductionContractChannel.Factory)
        {
            foreach (var recipe in ProductionCatalog.Recipes.Where(x => x.IsInternalPart && ProductionCatalog.OpeningDay(x.Difficulty) <= day))
                result.Add(new ProductionContractSpec { Kind = ProductionContractKind.Part, RecipeId = recipe.OutputId,
                    Family = ComponentRecipes.Definition(recipe.OutputId).Family.Key, Tier = recipe.Difficulty });
            return result;
        }
        for (var tier = 1; tier <= 5 && ProductionCatalog.OpeningDay(tier) <= day; tier++)
        {
            foreach (var family in new[] { "case", "motherboard", "cpu", "gpu", "ram", "ssd", "psu", "fan", "cooler" })
            {
                if (family == "gpu")
                {
                    foreach (var variant in new[] { "standard", "half", "over" }) result.Add(new ProductionContractSpec { Kind = ProductionContractKind.Whole,
                        Family = family, Tier = tier, Template = variant, MinimumVramGB = variant == "half" ? Math.Max(4, (Vram(tier) / 2 + 3) / 4 * 4) :
                            variant == "over" ? Math.Min(48, (Vram(tier) + 11) / 4 * 4) : Vram(tier) });
                }
                else result.Add(new ProductionContractSpec { Kind = ProductionContractKind.Whole, Family = family, Tier = tier,
                    MinimumRamGB = family == "ram" ? Ram(tier) : 0, MinimumStorageGB = family == "ssd" ? Storage(tier) : 0 });
            }
            foreach (var template in new[] { "workstation", "graphics", "office" })
                if (template != "office" || tier <= 3) result.Add(new ProductionContractSpec { Kind = ProductionContractKind.Computer, Family = "computer",
                    Template = template, Tier = tier, CpuTier = tier, GpuTier = template == "graphics" ? tier : 0,
                    MinimumRamGB = Ram(tier), MinimumStorageGB = Storage(template == "office" ? Math.Max(1, tier - 1) : tier),
                    MinimumVramGB = template == "graphics" ? Vram(tier) : 0 });
        }
        return result;
    }
    internal static ProductionContractOffer? Generate(int day, ProductionContractChannel channel, Func<int,int> draw,
        ProductionContractInventory inventory, ProductionContractSupplySnapshot supply)
    {
        if (day < ProductionCatalog.AccessDay(channel == ProductionContractChannel.Factory ? 12 : 18)) return null;
        var jitter = draw(3) - 1;
        var remaining=Targets(day,channel).ToList();
        while(remaining.Count!=0)
        {
        var feasible=remaining.ToArray();
        if (channel == ProductionContractChannel.Enterprise)
        {
            var computer = draw(100) >= 75;
            var subset = feasible.Where(x => (x.Kind == ProductionContractKind.Computer) == computer).ToArray();
            if (subset.Length != 0) feasible = subset;
        }
        var groups = feasible.GroupBy(x => x.Kind == ProductionContractKind.Computer ? x.Template : x.Family).ToArray();
        var group = groups[draw(groups.Length)].ToArray();
        if (group[0].Kind != ProductionContractKind.Part)
        {
            var tiers = group.GroupBy(x => x.Tier).ToArray(); group = tiers[draw(tiers.Length)].ToArray();
        }
        var chosen = group[0];
        if (chosen.Kind == ProductionContractKind.Whole && chosen.Family == "gpu")
        {
            int Weight(string variant) => variant == "standard" ? 50 : variant == "half" ? 30 : 20;
            var roll = draw(group.Sum(x => Weight(x.Template)));
            foreach (var value in group) { roll -= Weight(value.Template); if (roll < 0) { chosen = value; break; } }
        }
        else chosen = group[draw(group.Length)];
        for (var size = SizeIndex(draw(100)); size >= 0; size--)
        {
            var offer = Create(chosen, Quantity(chosen, size), day, jitter, inventory, supply);
            if (offer != null) return offer;
        }
        remaining.Remove(chosen);
        }
        return null;
    }
    internal static ProductionContractOffer? Create(ProductionContractSpec spec, int quantity, int day, int jitter,
        ProductionContractInventory inventory, ProductionContractSupplySnapshot supply)
    {
        ValidateSpec(spec);
        if (quantity < 1 || quantity > Quantity(spec, 2) || jitter is < -1 or > 1) throw new ArgumentOutOfRangeException(nameof(quantity));
        var demand = DemandForSupply(spec, quantity, inventory, day, supply.Incoming);
        var timing = ProductionContractSchedule.Plan(demand, inventory, supply, day,spec.Kind==ProductionContractKind.Computer?16:17);
        if (timing == null) return null;
        var delay = Math.Max(4, Math.Max(timing.WorkDays + 2 + jitter, timing.EarliestDays + 1));
        if (spec.Kind == ProductionContractKind.Computer) delay++;
        if (delay > 18) return null;
        var unit = UnitPrice(spec, day);
        return new ProductionContractOffer { Spec = Copy(spec), Quantity = quantity, OfferDay = day, DueDay = checked(day + delay),
            UnitPrice = unit, Bonus = Bonus(spec.Kind, quantity, unit), WorkDays = timing.WorkDays, EarliestDays = timing.EarliestDays,
            AvailableCount = demand.AvailableCount, Inputs = new Dictionary<string,int>(demand.ProductionInputs, StringComparer.Ordinal), RequiredOrders = timing.Orders };
    }
    internal static long UnitPrice(ProductionContractSpec spec, int day = int.MaxValue)
    {
        if (spec.Kind == ProductionContractKind.Part) return Up(ProductionCatalog.Find(spec.RecipeId).PerfectValue, 110);
        if (spec.Kind == ProductionContractKind.Computer) return Up(MinimumComputer(spec, day).Quote, 110);
        var value = ComponentValue(WholeParts(spec));
        var model = ComponentCatalog.Find(WholeId(spec.Family, spec.Tier))!;
        var marketPercent = 100;
        if (!model.Owner.IsCase && ComponentCatalog.IsHighEndEligible(model)) marketPercent += 20;
        if (ComponentCatalog.IsHighContrabandEligible(model)) marketPercent += 100;
        var normal = Up(value, marketPercent);
        return Up(normal, 106);
    }
    internal static long ComponentValue(IReadOnlyDictionary<string,int> parts)
    {
        if(!parts.ContainsKey("pcrepair.gpu_body"))return parts.Sum(x=>checked(ProductionCatalog.Find(x.Key).PerfectValue*x.Value));
        var facts=parts.SelectMany(entry=>Enumerable.Range(0,entry.Value).Select(_=>
        {
            var d=ComponentRecipes.Definition(entry.Key);var value=ProductionCatalog.Find(entry.Key).PerfectValue;
            return new ComponentPartFacts(d.Identifier,d.Identifier,d.Family.Key,d.Kind,d.Specification,"",1,1,0,3,d.Tier,d.CapacityGB,value,value,value,false,false,false);
        })).ToArray();
        return ComponentAssembly.GraphicsQuote(facts);
    }
    internal static bool ManufacturedMatches(ProductionContractSpec spec,string recipeId)
    {
        if(!ProductionCatalog.TryFind(recipeId,out var recipe))return false;
        if(spec.Kind==ProductionContractKind.Part)return spec.RecipeId==recipeId;
        if(spec.Kind!=ProductionContractKind.Whole)return false;
        var item=ComponentCatalog.Find(recipeId);
        return item!=null&&Matches(spec,new ProductionContractItemFacts { Family=Family(item.Owner.Stem),Tier=item.Tier,
            RamGB=item.Owner.Stem=="component_ram"?Ram(item.Tier):0,StorageGB=item.Owner.Stem=="component_hdd"?Storage(item.Tier):0,
            VramGB=item.Model.Gpu?.StandardMemoryGB??0 });
    }
    internal static Dictionary<string,int> WholeParts(ProductionContractSpec spec)
    {
        if (spec.Family == "cpu")
        {
            var cpu = ComponentCatalog.Find(WholeId("cpu", spec.Tier))!;
            var cheapest = ComponentCatalog.ModelsFor(cpu.Owner, cpu.Tier)
                .OrderBy(model => ProductionCatalog.Find(model.IntactId).PerfectValue).First();
            return new(StringComparer.Ordinal) { [cheapest.IntactId] = 1 };
        }
        if (spec.Family is "case" or "motherboard") return new(StringComparer.Ordinal) { [WholeId(spec.Family, spec.Tier)] = 1 };
        if (spec.Family == "gpu") return ProductionContractConfiguration.MinimumGraphicsParts(spec.Tier, spec.MinimumVramGB);
        var family = ComponentRecipes.Family(spec.Family); var result = new Dictionary<string,int>(StringComparer.Ordinal);
        foreach (var kind in family.Kinds)
        {
            var part = ComponentRecipes.DefaultPart(family, kind, spec.Tier); var count = family.DefaultCount(kind, spec.Tier);
            if (count > family.MaxCount(kind)) throw new InvalidOperationException("Contract capacity cannot fit component slots.");
            result[part.Identifier] = count;
        }
        return result;
    }
    internal static ProductionContractDemand Demand(ProductionContractSpec spec, int quantity, ProductionContractInventory inventory, int day = int.MaxValue) =>
        DemandForSupply(spec, quantity, inventory, day, Array.Empty<ProductionContractSupplyOrder>());

    private static ProductionContractDemand DemandForSupply(ProductionContractSpec spec, int quantity, ProductionContractInventory inventory,
        int day, IReadOnlyList<ProductionContractSupplyOrder> incoming)
    {
        var demand = new ProductionContractDemand(); var available = inventory.Items.Where(x => x.Eligible && x.Intact && x.Complete).ToList();
        var finished = available.Where(x => Matches(spec, x)).Take(quantity).ToArray();
        demand.AvailableCount = finished.Length; foreach (var item in finished) available.Remove(item);
        var needed = quantity - finished.Length;
        void Add(Dictionary<string,int> target, string id, int count) { if (count > 0) target[id] = checked(target.TryGetValue(id, out var old) ? old + count : count); }
        void Whole(ProductionContractSpec component, int count, IReadOnlyDictionary<string,int>? exactParts=null)
        {
            var held = available.Where(x => Matches(component, x)).Take(count).ToArray();
            foreach (var item in held) available.Remove(item);
            foreach (var part in exactParts??WholeParts(component)) Add(demand.GoodParts, part.Key, part.Value * (count - held.Length));
        }
        if (spec.Kind == ProductionContractKind.Part) Add(demand.GoodParts, spec.RecipeId, needed);
        else if (spec.Kind == ProductionContractKind.Whole)
        {
            if (ComponentCatalog.AmdEnabled && spec.Family == "cpu")
                ProductionContractPlatforms.Loose(spec.Tier, needed, day, inventory.Materials, incoming, demand.GoodParts);
            else Whole(spec, needed);
        }
        else if (needed != 0)
        {
            var components = ProductionContractConfiguration.Minimum(spec, day).Components;
            if (ComponentCatalog.AmdEnabled)
                ProductionContractPlatforms.Computers(components, needed, day, available, inventory.Materials, incoming, demand.GoodParts);
            else foreach (var component in components.OrderByDescending(x => x.Spec.MinimumStorageGB).ThenByDescending(x => x.Spec.MinimumRamGB))
                Whole(component.Spec, component.Count * needed, component.Parts);
        }
        foreach (var entry in demand.GoodParts.ToArray())
        {
            var held = available.Where(x => x.RecipeId == entry.Key).Take(entry.Value).ToArray();
            foreach (var item in held) available.Remove(item);
            var recipe = ProductionCatalog.Find(entry.Key); var count = (int)Math.Ceiling((entry.Value - held.Length) * 100m / recipe.BaseYieldPercent);
            if (count == 0) continue;
            demand.ProductionInputs[entry.Key] = count;
            foreach (var material in recipe.Materials) Add(demand.Materials, material.Key, checked(material.Value * count));
        }
        var tanks = inventory.CopyTanks();
        foreach (var input in demand.ProductionInputs)
        {
            var recipe = ProductionCatalog.Find(input.Key);
            if (recipe.MetalPoints == 0) continue;
            foreach (var count in ProductionContractSchedule.Batches(recipe, input.Value))
                Add(demand.Materials, "metal_ingot", ProductionContractInventory.AllocateIngots(tanks[recipe.Machine], recipe.MetalPoints * count));
        }
        return demand;
    }
    internal static string Family(string stem) => stem switch { "computer_case" => "case", "component_hdd" => "ssd", _ => stem.Substring("component_".Length) };
    internal sealed class Configuration
    {
        internal long Quote;
        internal Dictionary<string,int> Parts = new(StringComparer.Ordinal);
    }
    internal static Configuration MinimumComputer(ProductionContractSpec spec, int day = int.MaxValue)
    {
        var result=ProductionContractConfiguration.Minimum(spec,day);
        return new Configuration { Quote=result.Quote,Parts=new(result.Parts,StringComparer.Ordinal) };
    }
    internal static void ValidateSpec(ProductionContractSpec spec)
    {
        if (spec == null || !Enum.IsDefined(typeof(ProductionContractKind), spec.Kind) || spec.Tier is < 1 or > 5 || spec.MinimumRamGB < 0 || spec.MinimumStorageGB < 0 || spec.MinimumVramGB < 0)
            throw new InvalidOperationException("Invalid procurement specification.");
        if (spec.Kind == ProductionContractKind.Part && (!ProductionCatalog.TryFind(spec.RecipeId, out var recipe) || !recipe.IsInternalPart) ||
            spec.Kind == ProductionContractKind.Whole && !new[] { "case","motherboard","cpu","gpu","ram","ssd","psu","fan","cooler" }.Contains(spec.Family) ||
            spec.Kind == ProductionContractKind.Computer && (spec.CpuTier is < 1 or > 5 || spec.GpuTier is < 0 or > 5 || spec.MinimumRamGB < 1 || spec.MinimumStorageGB < 1))
            throw new InvalidOperationException("Unsupported procurement specification.");
    }
    internal static void Validate(ProductionContractOffer offer)
    {
        ValidateSpec(offer.Spec);
        // Existing whole-component orders keep their signed quantities, prices and bonuses.
        var frozenMaximum = offer.Spec.Kind == ProductionContractKind.Whole ? 10 : Quantity(offer.Spec, 2);
        if (offer.Quantity < 1 || offer.Quantity > frozenMaximum || offer.OfferDay < 0 || offer.DueDay < offer.OfferDay + 4 || offer.DueDay > offer.OfferDay + 18 ||
            offer.UnitPrice < 1 || offer.Bonus != Bonus(offer.Spec.Kind,offer.Quantity,offer.UnitPrice) || offer.WorkDays < 0 || offer.EarliestDays < 0 ||
            offer.AvailableCount < 0 || offer.AvailableCount > offer.Quantity || offer.Inputs.Any(x => !ProductionCatalog.TryFind(x.Key,out _) || x.Value < 1) ||
            offer.RequiredOrders.Any(x => !ProductionCatalog.Supplies.Any(s => s.ItemId == x.ItemId) || x.Quantity < 1 || x.ArrivalDay < x.OrderDay || !x.Existing && (long)x.ArrivalDay - x.OrderDay != ProductionSupplyRules.BasketLeadDays &&
                (x.OrderDay >= ProductionSupplyRules.BasketOpeningDay || (long)x.ArrivalDay - x.OrderDay != ProductionCatalog.AccessDay(2))))
            throw new InvalidOperationException("Invalid frozen procurement offer.");
    }
    private static ProductionContractSpec Copy(ProductionContractSpec s) => new() { Kind=s.Kind,Family=s.Family,RecipeId=s.RecipeId,Template=s.Template,Tier=s.Tier,CpuTier=s.CpuTier,GpuTier=s.GpuTier,
        MinimumRamGB=s.MinimumRamGB,MinimumStorageGB=s.MinimumStorageGB,MinimumVramGB=s.MinimumVramGB };
}
