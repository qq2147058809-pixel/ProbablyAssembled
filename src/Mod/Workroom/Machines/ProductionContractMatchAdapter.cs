using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

// Offer-time inventory reads and sale-time qualification share this one adapter.
// It never creates goods, mutates a machine, reserves stock or places supply orders.
internal static class ProductionContractMatchAdapter
{
    private sealed class Entry
    {
        internal string Identifier="",Part="",Composition="",Machine="",Crate="";
        internal int Identity;
        internal bool Broken;
        internal ProductionContractItemFacts Facts=null!;
    }
    private static readonly ConditionalWeakTable<GameItem,Entry> facts=new();
    [ThreadStatic] private static DisplayQuery? display;
    // Only the audited synchronous negotiation signature pass shares admission.
    // Live native children remain mutable: compare the qualification inputs on
    // each hit, rather than treating a matching root/revision as immutability.
    private readonly record struct NativeStamp(GameItem Item, GameInventory? Parent, string Identifier, int Identity, int Count,
        bool Owned, bool Broken, bool Forbidden, string Part, string Composition, string Machine, string Crate)
    {
        internal static NativeStamp Read(GameItem node) => new(node, node.parentInventory, node.identifier, node.uniqueId, node.unitCount,
            GeneralHelper.IsItemOwned(node), node.IsTag(ComponentCatalog.BrokenTag) || node.IsTag(MachineBrokenHelper.BROKEN_MACHINE_TAG),
            node.IsTag("NOT_FOR_RESALE") || node.IsTag("ITEM_BEHIND_LOCK_TAG") || node.IsTag(CaseUnboxing.LockedTagName),
            Raw(node, WorkroomComponentParts.PartTag), Raw(node, WorkroomComponentParts.CompositionTag),
            Raw(node, WorkroomMachineAssembly.Tag), Raw(node, WorkroomCrateContents.Tag));
    }
    private sealed record DisplayEntry(ProductionContractSpec Spec, long Epoch, long Revision, NativeStamp[] Tree, bool Allowed);
    private sealed class DisplayQuery : IDisposable
    {
        private readonly DisplayQuery? previous = display;
        private readonly WorkroomDriver? owner = WorkroomDriver.Current;
        private readonly bool enabled;
        private readonly Dictionary<GameItem, DisplayEntry> entries = new();
        internal DisplayQuery(bool enabled) { this.enabled = enabled; display = this; }
        internal bool Evaluate(ProductionContractSpec spec, GameItem item)
        {
            if (!enabled || owner == null || !ReferenceEquals(owner, WorkroomDriver.Current)) return MatchCurrent(spec, item);
            var state = owner.Storage.State;
            var children = item.FindAllChildItems();
            var length = children.Count + 1;
            var reuse = entries.TryGetValue(item, out var entry) && ReferenceEquals(entry.Spec, spec) &&
                entry.Epoch == state.Epoch && entry.Revision == state.Revision && entry.Tree.Length == length;
            var tree = reuse ? entry!.Tree : new NativeStamp[length];
            for (var i = 0; i < length; i++)
            {
                var current = NativeStamp.Read(i == 0 ? item : children[i - 1]);
                if (reuse)
                {
                    if (tree[i].Equals(current)) continue;
                    // Preserve the published entry until a changed candidate has been requalified.
                    tree = (NativeStamp[])tree.Clone();
                    reuse = false;
                }
                tree[i] = current;
            }
            if (reuse) return entry!.Allowed;
            var allowed = MatchCurrent(spec, item);
            entries[item] = new DisplayEntry(spec, state.Epoch, state.Revision, tree, allowed);
            return allowed;
        }
        public void Dispose() { entries.Clear(); display = previous; }
    }
    private static string Raw(GameItem item, string key) =>
        item.state.dict.TryGetValue(key, out var tag) && tag.valueEnabled ? tag.valueString : "";
    internal static IDisposable BeginDisplayQuery() => new DisplayQuery(true);
    internal static IDisposable FreshQuery() => new DisplayQuery(false);
    internal static ProductionContractOffer? Generate(WorkroomDriver driver,int day,ProductionContractChannel channel,Func<int,int> draw)
    {
        if (!driver.SessionValid || !driver.Storage.State.Ready || driver.ProductionSupplies.CurrentOrders is not { } orders) return null;
        var inventory=Inventory(driver,null);
        return ProductionContractRules.Generate(day,channel,draw,inventory,Supply(orders,day));
    }
    internal static int AvailableCount(WorkroomDriver driver,ProductionContractSpec spec) =>
        !driver.SessionValid || !driver.Storage.State.Ready ? 0 : Inventory(driver,spec).Items.Count(x=>ProductionContractRules.Matches(spec,x));
    internal static bool Matches(ProductionContractSpec spec,GameItem item)
    {
        if(item==null||item.unitCount!=1||!GeneralHelper.IsItemOwned(item)||!Relevant(item.identifier,spec))return false;
        if(item.IsTag("NOT_FOR_RESALE")||item.IsTag("ITEM_BEHIND_LOCK_TAG")||item.IsTag(CaseUnboxing.LockedTagName))return false;
        return display?.Evaluate(spec,item) ?? MatchCurrent(spec,item);
    }
    private static bool MatchCurrent(ProductionContractSpec spec, GameItem item) =>
        !CollectionProtection.ProtectedDisposition(item) && ProductionContractRules.Matches(spec, ReadFacts(item));
    internal static bool Matches(ProductionContractSpec spec,WorkroomItemCodec.Snapshot item) => ProductionContractRules.Matches(spec,Facts(item));
    private static bool Relevant(string identifier,ProductionContractSpec? spec)
    {
        var id=Core.Clean(identifier);
        if(spec==null)return id==ProductionMaterialCrate.Id||ProductionCatalog.Supplies.Any(x=>x.ItemId==id)||ComponentCatalog.Find(id)!=null||
            ProductionCatalog.TryFind(id,out _)||ProductionCycleMachine.IsMachine(id);
        if(spec.Kind==ProductionContractKind.Part)return id==spec.RecipeId;
        var component=ComponentCatalog.Find(id);
        return component!=null&&(spec.Kind==ProductionContractKind.Computer?component.Owner.IsCase:ProductionContractRules.Family(component.Owner.Stem)==spec.Family);
    }
    internal static ProductionContractInventory Inventory(WorkroomDriver driver,ProductionContractSpec? only)
    {
        var result=new ProductionContractInventory();var seen=new HashSet<int>();var machines=new Dictionary<int,string>();
        foreach(var record in driver.Storage.State.Items)
        {
            if(record.Place is not ("box" or "room")||!Relevant(record.Item.Identifier,only))continue;
            Add(record.Item);
        }
        var verifiedSources = new Dictionary<GameGridInventory, bool>();
        foreach(var source in WorkroomStorage.Sources())
        foreach(var item in source.childItems.ToArray())
        {
            if(item==null||seen.Contains(item.uniqueId)||!Relevant(item.identifier,only))continue;
            // A legacy loose die stack can be split on this owned inventory. Count its
            // real units for forecasting; CanTransfer still admits only single originals.
            if (only == null && ProductionCatalog.IsDieSupply(item.identifier) && item.unitCount > 1)
            {
                if (!driver.Storage.State.Ready || item.uniqueId == 0 || !WorkroomStorage.Contains(source, item) ||
                    !GeneralHelper.IsItemOwned(item) || item.IsTag(ComponentCatalog.BrokenTag) || item.IsTag(MachineBrokenHelper.BROKEN_MACHINE_TAG) ||
                    item.IsTag("NOT_FOR_RESALE") || item.IsTag("ITEM_BEHIND_LOCK_TAG") || item.IsTag(CaseUnboxing.LockedTagName) ||
                    item.IsTag(WorkroomComponentParts.CompositionTag) || item.IsTag(WorkroomMachineAssembly.Tag) ||
                    item.FindAllChildItems().Count != 0 || CollectionProtection.ProtectedDisposition(item)) continue;
                if (!verifiedSources.TryGetValue(source, out var verified))
                    verifiedSources[source] = verified = NativeInventoryAccess.InventoryKey(source).Length != 0;
                if (!verified) continue;
                seen.Add(item.uniqueId);
                result.Materials.TryGetValue(item.identifier, out var previous);
                result.Materials[item.identifier] = checked(previous + item.unitCount);
                continue;
            }
            if(!NativeInventoryAccess.CanTransfer(item))continue;
            if(ProductionCycleMachine.IsMachine(item.identifier))
            {seen.Add(item.uniqueId);machines[item.uniqueId]=item.identifier;continue;}
            if(CollectionProtection.ProtectedDisposition(item)||item.IsTag("NOT_FOR_RESALE")||item.IsTag("ITEM_BEHIND_LOCK_TAG")||item.IsTag(CaseUnboxing.LockedTagName))continue;
            if(item.identifier==ProductionMaterialCrate.Id||ProductionCatalog.Supplies.Any(x=>x.ItemId==item.identifier))Add(WorkroomItemCodec.Capture(item));
            else {seen.Add(item.uniqueId);var current=ReadFacts(item);if(current.Eligible)result.Items.Add(current);}
        }
        if(only==null)
        {
            var schedules=driver.Production.Schedules().ToDictionary(x=>x.NativeId);
            foreach(var owned in machines)
            {
                if(ProductionCycleMachine.Kind(owned.Value) is not { } kind)continue;
                var hasSchedule=schedules.TryGetValue(owned.Key,out var schedule);
                if (schedule?.Unavailable == true) continue;
                var nights=hasSchedule?schedule!.Queue.Sum(x=>(Math.Max(0,x.Required-x.Progress)+99)/100):0;
                if(!result.MachineReadyDays.TryGetValue(kind,out var current)||nights<current)result.MachineReadyDays[kind]=nights;
                if(kind==ProductionMachine.CaseFormer)result.MetalBalances.Add(hasSchedule?schedule!.MetalPoints:0);
                if(kind==ProductionMachine.PartsMill)result.MillMetalBalances.Add(hasSchedule?schedule!.MetalPoints:0);
            }
        }
        return result;
        void Add(WorkroomItemCodec.Snapshot item)
        {
            if(item.Nodes.Count==0||!seen.Add(item.Nodes[0].UniqueId))return;
            if(ProductionCycleMachine.IsMachine(item.Identifier)){machines[item.Nodes[0].UniqueId]=item.Identifier;return;}
            if (ProductionCatalog.IsDieSupply(item.Identifier) && item.Count > 1 && item.Nodes.Count == 1 &&
                item.Nodes[0].Composition == null && item.Nodes[0].Machine == null && item.Nodes[0].SlotItems.Count == 0 &&
                Unrestricted(item))
            {
                result.Materials.TryGetValue(item.Identifier, out var prior);
                result.Materials[item.Identifier] = checked(prior + item.Count);
                return;
            }
            if(!Usable(item) || item.Identifier == "metal_ingot" && ProductionRuntime.MetalValue(item) == 0)return;
            if (ProductionMaterialCrate.TryRead(item, out var material, out var quantity))
            {
                result.Materials.TryGetValue(material, out var previous);
                result.Materials[material] = checked(previous + quantity);
                return;
            }
            if(ProductionCatalog.Supplies.Any(x=>x.ItemId==item.Identifier)&&WorkroomItemCodec.IsUnassembledSingle(item))
            {result.Materials[item.Identifier]=(result.Materials.TryGetValue(item.Identifier,out var count)?count:0)+item.Count;return;}
            var facts=Facts(item);if(facts.Eligible)result.Items.Add(facts);
        }
    }
    private static ProductionContractItemFacts ReadFacts(GameItem item)
    {
        // Physical children have independent live tags. Their full graph is
        // rechecked; virtual assemblies instead invalidate on their saved text.
        if(item.FindAllChildItems().Count!=0)return Facts(WorkroomItemCodec.Capture(item));
        string Raw(string key)=>item.state.dict.TryGetValue(key,out var tag)&&tag.valueEnabled?tag.valueString:"";
        var part=Raw(WorkroomComponentParts.PartTag);var composition=Raw(WorkroomComponentParts.CompositionTag);var machine=Raw(WorkroomMachineAssembly.Tag);var crate=Raw(WorkroomCrateContents.Tag);
        var broken=item.IsTag(ComponentCatalog.BrokenTag)||item.IsTag(MachineBrokenHelper.BROKEN_MACHINE_TAG);
        var entry=facts.GetValue(item,_=>new Entry());
        if(entry.Facts!=null&&entry.Identifier==item.identifier&&entry.Identity==item.uniqueId&&entry.Part==part&&entry.Composition==composition&&entry.Machine==machine&&entry.Crate==crate&&entry.Broken==broken)
            return entry.Facts;
        var current=Facts(WorkroomItemCodec.Capture(item));
        entry.Identifier=item.identifier;entry.Identity=item.uniqueId;entry.Part=part;entry.Composition=composition;entry.Machine=machine;entry.Crate=crate;entry.Broken=broken;entry.Facts=current;
        return current;
    }
    internal static ProductionContractSupplySnapshot Supply(ProductionSupplyRules.Document value,int day)
    {
        var result=new ProductionContractSupplySnapshot { NextDieDay=value.LastDieOrderDay+4 };
        foreach(var cooldown in value.MaterialNextDay)result.MaterialNextDay[cooldown.Key]=cooldown.Value;
        AddCompanyOrders(ProductionSupplyChannel.Materials,result.MaterialOrders);
        AddCompanyOrders(ProductionSupplyChannel.Dies,result.DieOrders);
        foreach(var order in value.Orders)
        {
            if (!ProductionCatalog.SupplyAvailable(order.ItemId))
            {
                // A withdrawn early CPU line still occupies the single pre-company reservation.
                if (ProductionSupplyRules.EarlyMix(order))
                    result.DieBusyUntil = Math.Max(result.DieBusyUntil, ProductionSupplyRules.BasketOpeningDay);
                continue;
            }
            var arrival=Math.Max(day,order.DueDay);
            if(!ProductionSupplyRules.CompanyBatch(order))
            {
                var supply=ProductionCatalog.Supply(order.ItemId);
                if(supply.Channel==ProductionSupplyChannel.Dies)result.DieBusyUntil=Math.Max(result.DieBusyUntil,arrival);
                else
                {
                    result.MaterialBusyUntil=Math.Max(result.MaterialBusyUntil,arrival);
                    if(order.ArrivedDay<0)result.MaterialNextDay[order.ItemId]=arrival+supply.ReorderDays;
                }
            }
            if(order.Quantity>order.Purchased)result.Incoming.Add(new ProductionContractSupplyOrder { ItemId=order.ItemId,Quantity=order.Quantity-order.Purchased,
                OrderDay=order.OrderDay,ArrivalDay=arrival,Existing=true });
        }
        return result;

        void AddCompanyOrders(ProductionSupplyChannel channel,ProductionContractCompanyOrders company)
        {
            company.NextOrderDay=ProductionSupplyRules.NextBasketDay(value,channel);
            // A mixed legacy basket still reserves a slot only for each company carrying its goods.
            foreach(var basket in ProductionSupplyRules.SavedCompanyOrders(value,channel).Where(ProductionSupplyRules.CompanyBatch).GroupBy(order=>order.BasketId))
                // A single dormant row keeps its basket open until the platform returns.
                company.ReleaseDays.Add(basket.Any(order => !ProductionCatalog.SupplyAvailable(order.ItemId))
                    ? int.MaxValue : Math.Max(day, basket.Max(order => order.DueDay)));
        }
    }

    private static bool Usable(WorkroomItemCodec.Snapshot item) => item.Count == 1 && Unrestricted(item);
    private static bool Unrestricted(WorkroomItemCodec.Snapshot item) => WorkroomComponentAssembly.Intact(item)&&
        !CollectionProtection.Contains(item)&&!WorkroomItemCodec.Identities(item).Any(CollectionAcquisition.BoxReward)&&!Forbidden(item);
    private static bool Forbidden(WorkroomItemCodec.Snapshot item)
    {
        foreach(var node in item.Nodes)
        {
            bool Active(string key) => node.State.TryGetValue(key,out var original)&&(bool?)original["valueEnabled"]==true||
                node.ModifiedState.TryGetValue(key,out var modified)&&(bool?)modified["valueEnabled"]==true;
            if(Active("NOT_FOR_RESALE")||Active("ITEM_BEHIND_LOCK_TAG")||Active(CaseUnboxing.LockedTagName))return true;
            if(node.Composition?.Any(Forbidden)==true||node.SlotItems.Any(Forbidden)||node.Machine is { } machine&&
                (Forbidden(machine.Body)||machine.Parts.Any(x=>Forbidden(x.Item))))return true;
        }
        return false;
    }
    internal static ProductionContractItemFacts Facts(WorkroomItemCodec.Snapshot item)
    {
        var facts=new ProductionContractItemFacts { Eligible=false,Intact=false,Complete=false };
        WorkroomItemCodec.Validate(item);
        if(!Usable(item))return facts;
        facts.NativeId=item.Nodes[0].UniqueId;facts.Intact=true;
        if(ProductionCatalog.TryFind(item.Identifier,out var recipe)&&recipe.IsInternalPart&&item.Nodes[0].Part!=null&&WorkroomItemCodec.IsUnassembledSingle(item))
        {facts.Eligible=facts.Complete=true;facts.Family=PCExpansion.Logic.Workroom.ComponentRecipes.Definition(item.Identifier).Family.Key;facts.RecipeId=item.Identifier;facts.Tier=recipe.Difficulty;return facts;}
        var component=ComponentCatalog.Find(item.Identifier);
        if(component==null)return facts;
        facts.Family=ProductionContractRules.Family(component.Owner.Stem);
        facts.ModelId=component.Model.IntactId;
        facts.Tier=facts.Family is "case" or "cpu" or "motherboard"?component.Tier:WorkroomComponentAssembly.Configuration(item);
        facts.Eligible=true;
        if(item.Nodes[0].Machine is { } machine)
        {
            var assessment=WorkroomMachineAssembly.Assess(machine);facts.Complete=assessment.Complete;
            if(machine.Kind!=WorkroomMachineAssembly.Case) { facts.AssembledBoard = true; return facts; }
            facts.Computer=true;
            foreach(var installed in machine.Parts)Collect(installed.Item);
            facts.CpuTier=facts.Components.Where(x=>x.Family=="cpu").Select(x=>x.Tier).DefaultIfEmpty(0).Max();
            facts.RamGB=facts.Components.Sum(x=>x.RamGB);facts.StorageGB=facts.Components.Sum(x=>x.StorageGB);
            var configuration=MachineBenchmark.Read(machine,assessment);
            facts.PowerSufficient=configuration.PowerRatio>=1&&!double.IsNaN(configuration.PowerRatio);
            return facts;
        }
        facts.Complete=item.Nodes[0].SlotItems.Count==0&&item.Nodes.Count==1;
        var capacity=checked((int)WorkroomComponentAssembly.Capacity(item));
        if(facts.Family=="ram")facts.RamGB=capacity;
        if(facts.Family=="ssd")facts.StorageGB=capacity;
        if (facts.Family == "gpu")
        {
            var gpu = MachineBenchmark.ReadOrdinaryGpu(item, component);
            facts.ModelId = gpu.ModelItem.Model.IntactId;
            facts.Tier = gpu.ModelItem.Tier;
            facts.VramGB = checked((int)gpu.UsableMemoryGB);
        }
        if (facts.Family == "psu")
        {
            var family = ComponentRecipes.Family("psu");
            facts.WorkingWatts = item.Nodes[0].Composition is { } parts
                ? checked((int)ComponentAssembly.RatedPower(ComponentFacts.Parts(parts), true))
                : family.DefaultCount("power", component.Tier) * ComponentRecipes.PsuWatts(ComponentRecipes.DefaultPart(family, "power", component.Tier).Tier);
        }
        return facts;
        void Collect(WorkroomItemCodec.Snapshot nested)
        {
            if(nested.Nodes[0].Machine is { } board)
            {
                foreach(var installed in board.Parts)Collect(installed.Item);
            }
            else facts.Components.Add(Facts(nested));
        }
    }
}
