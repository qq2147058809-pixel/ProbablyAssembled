using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Benchmark;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

// Enumerate physical component recipes, not factory-standard whole-item prices.
// A cheap large SSD may use a lower-tier controller; PSU/RAM also allow mixtures.
internal static class ProductionContractConfiguration
{
    internal sealed class Component
    {
        internal ProductionContractSpec Spec=new();
        internal int Count=1;
        internal long Value;
        internal Dictionary<string,int> Parts=new(StringComparer.Ordinal);
    }
    internal sealed class Result
    {
        internal long Quote;
        internal int PremiumPercent;
        internal readonly Dictionary<string,int> Parts=new(StringComparer.Ordinal);
        internal readonly List<Component> Components=new();
    }
    private sealed class Variant
    {
        internal string Family="";
        internal string? ModelId;
        internal int Tier,Capacity,Watts;
        internal long Value;
        internal Dictionary<string,int> Parts=new(StringComparer.Ordinal);
    }
    private sealed class StorageOption
    {
        internal int MinimumTier,MaximumTier,Count;
        internal long Value;
        internal Variant First=null!,Second=null!;
    }
    private static readonly Dictionary<int,List<Variant>> variants=new();
    private static readonly Dictionary<string,Result> minima=new(StringComparer.Ordinal);
    internal static void ClearModelCache() { variants.Clear(); minima.Clear(); }
    internal static Result Minimum(ProductionContractSpec spec,int day)
    {
        var maximum=Enumerable.Range(1,5).Where(t=>ProductionCatalog.OpeningDay(t)<=day).DefaultIfEmpty(0).Max();
        var key=string.Join("/",spec.CpuTier,spec.GpuTier,spec.MinimumRamGB,spec.MinimumStorageGB,spec.MinimumVramGB,maximum);
        if(minima.TryGetValue(key,out var known))return Clone(known);
        if(spec.CpuTier<1||spec.CpuTier>maximum)throw new InvalidOperationException("Required CPU is not open.");
        var all=Variants(maximum);var cpu=spec.CpuTier;
        var graphics=all.Where(x=>x.Family=="gpu"&&x.Tier>=Math.Max(1,spec.GpuTier)&&x.Capacity>=Math.Max(4,spec.MinimumVramGB))
            .GroupBy(x=>x.Tier).Select(g=>g.OrderBy(x=>x.Value).First()).ToArray();
        var fans=all.Where(x=>x.Family=="fan").ToArray();var coolers=all.Where(x=>x.Family=="cooler").ToArray();
        var storage=Storage(all.Where(x=>x.Family=="ssd").ToArray(),spec.MinimumStorageGB);
        var ramOptions=new List<(Variant Variant,int Count,long Value)>();
        for(var tier=1;tier<=5;tier++)for(var count=1;count<=4;count++)
        {
            var minimum=(spec.MinimumRamGB+count-1)/count;
            var ram=all.Where(x=>x.Family=="ram"&&x.Tier==tier&&x.Capacity>=minimum).OrderBy(x=>x.Value).FirstOrDefault();
            if(ram!=null)ramOptions.Add((ram,count,ram.Value*count));
        }
        Result? best=null;
        var cpus=ComponentCatalog.ModelsFor(ComponentCatalog.Find(ProductionContractRules.WholeId("cpu",cpu))!.Owner,cpu);
        var boards=ComponentCatalog.All.Single(type=>type.Tag==ComponentCatalog.MotherboardTag);
        var platforms=Enumerable.Range(1,maximum).ToDictionary(t=>t,t=>
            (from processor in cpus
             from boardModel in ComponentCatalog.ModelsFor(boards,t)
             where ComponentCatalog.Compatible(boardModel,processor)
             orderby processor.Value(false)+boardModel.Value(false)
             select (Cpu:processor,Board:boardModel)).First());
        var caseTier=Enumerable.Range(1,maximum).OrderBy(t=>HardwareEconomyPrices.Component("computer_case",t)).First();
        var caseValue=HardwareEconomyPrices.Component("computer_case",caseTier);
        for(var board=1;board<=maximum;board++)
        foreach(var gpu in graphics)
        {
            BenchmarkOperatingModel.TryRatios(cpu,new[]{gpu.Tier},1,1,new[]{1},out var inverseLoad,out _);
            var load=(int)Math.Ceiling(1/inverseLoad-1e-9);
            var powers=all.Where(x=>x.Family=="psu"&&x.Watts>=load).GroupBy(x=>x.Tier).Select(g=>g.OrderBy(x=>x.Value).First()).ToArray();
            var platform=platforms[board];
            var boardValue=platform.Board.Value(false); var cpuValue=platform.Cpu.Value(false);
            var ramSlots=MachineLayout.Count("motherboard","ram",board);var storageSlots=MachineLayout.Count("motherboard","ssd",board);
            foreach(var ram in ramOptions)
            {
                if(ram.Count>ramSlots)continue;
                foreach(var ssd in storage)
                {
                    if(ssd.Count>storageSlots)continue;
                    var low=Math.Min(Math.Min(board,cpu),Math.Min(Math.Min(gpu.Tier,ram.Variant.Tier),ssd.MinimumTier));
                    var high=Math.Max(Math.Max(board,cpu),Math.Max(Math.Max(gpu.Tier,ram.Variant.Tier),ssd.MaximumTier));
                    if(high-low>3)continue;
                    foreach(var psu in powers)
                    foreach(var fan in fans)
                    foreach(var cooler in coolers)
                    {
                        var minimum=Math.Min(low,Math.Min(psu.Tier,Math.Min(fan.Tier,cooler.Tier)));
                        var maximumTier=Math.Max(high,Math.Max(psu.Tier,Math.Max(fan.Tier,cooler.Tier)));
                        if(maximumTier-minimum>3)continue;
                        var otherHigh=Math.Max(Math.Max(board,ram.Variant.Tier),Math.Max(ssd.MaximumTier,Math.Max(fan.Tier,cooler.Tier)));
                        var premium=cpu<=maximumTier-1&&gpu.Tier<=maximumTier-1?10:
                            psu.Tier>=Math.Max(cpu,gpu.Tier)-1&&otherHigh<cpu&&otherHigh<gpu.Tier?30:20;
                        var value=checked(caseValue+boardValue+cpuValue+gpu.Value+ram.Value+ssd.Value+psu.Value+fan.Value+cooler.Value);
                        var quote=MachineAssessment.ApplyBonus(value,premium);
                        if(best!=null&&quote>=best.Quote)continue;
                        best=new Result { Quote=quote,PremiumPercent=premium };
                        AddBare(best,"case",caseTier,caseValue);AddBare(best,"motherboard",board,boardValue,platform.Board.IntactId);AddBare(best,"cpu",cpu,cpuValue,platform.Cpu.IntactId);
                        Add(best,gpu,1);Add(best,ram.Variant,ram.Count);Add(best,ssd.First,1);if(ssd.Count==2)Add(best,ssd.Second,1);
                        Add(best,psu,1);Add(best,fan,1);Add(best,cooler,1);
                    }
                }
            }
        }
        if(best==null)throw new InvalidOperationException("No feasible minimum computer configuration.");
        minima[key]=best;return Clone(best);
    }
    private static List<StorageOption> Storage(Variant[] items,int minimum)
    {
        var result=new List<StorageOption>();
        for(var first=1;first<=5;first++)
        {
            var one=items.Where(x=>x.Tier==first&&x.Capacity>=minimum).OrderBy(x=>x.Value).FirstOrDefault();
            if(one!=null)result.Add(new StorageOption { MinimumTier=first,MaximumTier=first,Count=1,Value=one.Value,First=one });
            for(var second=first;second<=5;second++)
            {
                StorageOption? best=null;
                foreach(var a in items.Where(x=>x.Tier==first))foreach(var b in items.Where(x=>x.Tier==second))
                    if(a.Capacity+b.Capacity>=minimum&&(best==null||a.Value+b.Value<best.Value))
                        best=new StorageOption { MinimumTier=first,MaximumTier=second,Count=2,Value=a.Value+b.Value,First=a,Second=b };
                if(best!=null)result.Add(best);
            }
        }
        return result;
    }
    private static IEnumerable<Variant> GraphicsVariants(int tier, bool includeEightGB)
    {
        var type = ComponentCatalog.All.Single(item => item.Tag == ComponentCatalog.GpuTag);
        foreach (var model in ComponentCatalog.ModelsFor(type, tier))
        for (var four = 0; four <= 6; four++)
        for (var eight = 0; eight <= (includeEightGB ? 6 - four : 0); eight++)
        {
            if (four + eight == 0) continue;
            var parts = new Dictionary<string,int>(StringComparer.Ordinal)
            {
                ["pcrepair.gpu_body"] = 1,
                [model.Gpu!.CoreId] = 1
            };
            if (four > 0) parts["pcrepair.gpu_memory_4gb"] = four;
            if (eight > 0) parts["pcrepair.gpu_memory_8gb"] = eight;
            yield return new Variant { Family = "gpu", ModelId = model.IntactId, Tier = tier, Capacity = four * 4 + eight * 8,
                Value = ProductionContractRules.ComponentValue(parts), Parts = parts };
        }
    }
    internal static Dictionary<string,int> MinimumGraphicsParts(int tier, int capacity)
    {
        var family = ComponentRecipes.Family("gpu");
        var standardMemory = ComponentRecipes.DefaultPart(family, "memory", tier).Identifier;
        var best = GraphicsVariants(tier, includeEightGB: true)
            .Where(variant => variant.Capacity >= capacity)
            .OrderBy(variant => variant.Value)
            .ThenBy(variant => variant.Parts.Keys.Count(id => id.StartsWith("pcrepair.gpu_memory_", StringComparison.Ordinal) && id != standardMemory))
            .FirstOrDefault();
        return best?.Parts ?? throw new InvalidOperationException("Contract capacity cannot fit component slots.");
    }
    internal static IEnumerable<(int Tier, int Watts, long Value, Dictionary<string,int> Parts)> PowerOptions(int day)
    {
        var maximum = Enumerable.Range(1, 5).Last(tier => ProductionCatalog.OpeningDay(tier) <= day);
        return Variants(maximum).Where(x => x.Family == "psu").OrderBy(x => x.Value)
            .Select(x => (x.Tier, x.Watts, x.Value, x.Parts));
    }

    private static List<Variant> Variants(int maximum)
    {
        if(variants.TryGetValue(maximum,out var cached))return cached;
        var result=new List<Variant>();
        bool Open(string id)=>ProductionCatalog.Find(id).Difficulty<=maximum;
        void Put(string family,int tier,int capacity,int watts,Dictionary<string,int> parts)
        {
            if(parts.Keys.Any(id=>!Open(id)))return;
            result.Add(new Variant { Family=family,Tier=tier,Capacity=capacity,Watts=watts,Value=ProductionContractRules.ComponentValue(parts),Parts=parts });
        }
        var eightGBOpen = Open("pcrepair.gpu_memory_8gb");
        for (var tier = 1; tier <= maximum; tier++)
            result.AddRange(GraphicsVariants(tier, eightGBOpen));
        for(var four=0;four<=6;four++)for(var eight=0;four+eight<=6;eight++)for(var sixteen=0;four+eight+sixteen<=6;sixteen++)
        {
            var capacity=four*4+eight*8+sixteen*16;if(capacity==0)continue;
            var parts=new Dictionary<string,int>(StringComparer.Ordinal){["pcrepair.ram_body"]=1};
            if(four>0)parts["pcrepair.ram_memory_4gb"]=four;if(eight>0)parts["pcrepair.ram_memory_8gb"]=eight;if(sixteen>0)parts["pcrepair.ram_memory_16gb"]=sixteen;
            Put("ram",ComponentRecipes.RamTier(capacity),capacity,0,parts);
        }
        for(var controller=1;controller<=maximum;controller++)for(var small=0;small<=4;small++)for(var medium=0;medium+small<=4;medium++)for(var large=0;small+medium+large<=4;large++)
        {
            var capacity=small*256+medium*512+large*1024;if(capacity==0)continue;
            var parts=new Dictionary<string,int>(StringComparer.Ordinal){["pcrepair.ssd_body"]=1,["pcrepair.ssd_controller_t"+controller]=1};
            if(small>0)parts["pcrepair.ssd_flash_256gb"]=small;if(medium>0)parts["pcrepair.ssd_flash_512gb"]=medium;if(large>0)parts["pcrepair.ssd_flash_1024gb"]=large;
            Put("ssd",controller,capacity,0,parts);
        }
        var caps=new int[maximum];
        void Capacitors(int tier,int count,int watts)
        {
            if(tier>maximum)
            {
                if(count==0)return;var parts=new Dictionary<string,int>(StringComparer.Ordinal){["pcrepair.psu_body"]=1};
                for(var i=0;i<caps.Length;i++)if(caps[i]>0)parts["pcrepair.psu_power_t"+(i+1)]=caps[i];
                Put("psu",ComponentRecipes.PsuTier(watts),0,watts,parts);return;
            }
            for(var n=0;n+count<=6;n++){caps[tier-1]=n;Capacitors(tier+1,count+n,watts+n*ComponentRecipes.PsuWatts(tier));}
        }
        Capacitors(1,0,0);
        for(var tier=1;tier<=maximum;tier++)
        {
            Put("fan",tier,0,0,new(StringComparer.Ordinal){["pcrepair.fan_body"]=1,["pcrepair.fan_rotor_t"+tier]=1});
            Put("cooler",tier,0,0,new(StringComparer.Ordinal){["pcrepair.cooler_body"]=1,["pcrepair.cooler_thermal_t"+tier]=1,["pcrepair.cooler_fan_standard"]=1});
        }
        // At the same tier, a no-dearer option with at least its capacity/power dominates.
        result=result.Where(x=>!result.Any(y=>!ReferenceEquals(x,y)&&y.Family==x.Family&&y.Tier==x.Tier&&y.Value<=x.Value&&
            y.Capacity>=x.Capacity&&y.Watts>=x.Watts&&(y.Value<x.Value||y.Capacity>x.Capacity||y.Watts>x.Watts))).ToList();
        variants[maximum]=result;return result;
    }
    private static void AddBare(Result result,string family,int tier,long value,string? modelId=null)
    {
        var id=modelId??ProductionContractRules.WholeId(family,tier);
        result.Components.Add(new Component { Spec=new ProductionContractSpec { Kind=ProductionContractKind.Whole,Family=family,Tier=tier },Value=value,Parts=new(StringComparer.Ordinal){[id]=1} });
        result.Parts[id]=(result.Parts.TryGetValue(id,out var count)?count:0)+1;
    }
    private static void Add(Result result,Variant variant,int count)
    {
        result.Components.Add(new Component { Spec=new ProductionContractSpec { Kind=ProductionContractKind.Whole,Family=variant.Family,Tier=variant.Tier,
            MinimumRamGB=variant.Family=="ram"?variant.Capacity:0,MinimumStorageGB=variant.Family=="ssd"?variant.Capacity:0,MinimumVramGB=variant.Family=="gpu"?variant.Capacity:0 },
            Count=count,Value=variant.Value,Parts=new(variant.Parts,StringComparer.Ordinal) });
        var id=variant.ModelId??ProductionContractRules.WholeId(variant.Family,variant.Tier);
        result.Parts[id]=(result.Parts.TryGetValue(id,out var old)?old:0)+count;
    }
    private static Result Clone(Result source)
    {
        var result=new Result { Quote=source.Quote,PremiumPercent=source.PremiumPercent };
        foreach(var part in source.Parts)result.Parts[part.Key]=part.Value;
        foreach(var c in source.Components)result.Components.Add(new Component { Count=c.Count,Value=c.Value,Parts=new(c.Parts,StringComparer.Ordinal),Spec=new ProductionContractSpec {
            Kind=c.Spec.Kind,Family=c.Spec.Family,Tier=c.Spec.Tier,MinimumRamGB=c.Spec.MinimumRamGB,MinimumStorageGB=c.Spec.MinimumStorageGB,MinimumVramGB=c.Spec.MinimumVramGB } });
        return result;
    }
}
