using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

// Use the contract horizon and the real supplier calendar.
// Enumerate the legacy channel sequences and fill each shared basket at the earliest feasible day.
// Production starts can include intentional idle nights. Materials are consumed across all machines.
internal static class ProductionContractSchedule
{
    internal sealed class Result
    {
        internal int WorkDays, EarliestDays;
        internal List<ProductionContractSupplyOrder> Orders = new();
    }
    private sealed class Job
    {
        internal string Id = "";
        internal int Machine, Count, Nights;
        internal bool UsesTank;
        internal int PreviousMelt = -1;
        internal Dictionary<string,int> Materials = new(StringComparer.Ordinal);
    }
    private sealed class WorkSubset
    {
        internal int Work;
        internal int[] Needs=Array.Empty<int>();
    }
    private sealed class Cuts
    {
        internal string[] Keys=Array.Empty<string>();
        internal List<WorkSubset>[] Subsets=Array.Empty<List<WorkSubset>>();
        internal int[] Work=Array.Empty<int>(),Longest=Array.Empty<int>();
    }
    private readonly record struct State(ulong Started, int Former, int Mill, int Chip)
    {
        internal int Finish(int machine) => machine == 0 ? Former : machine == 1 ? Mill : Chip;
        internal State Start(int index, Job job, int day) => job.Machine switch {
            0 => this with { Started = Started | 1UL << index, Former = day + job.Nights },
            1 => this with { Started = Started | 1UL << index, Mill = day + job.Nights },
            _ => this with { Started = Started | 1UL << index, Chip = day + job.Nights } };
    }
    internal static IReadOnlyList<int> Batches(ProductionRecipe recipe, int count)
    {
        var nights = new int[count + 1]; var first = new int[count + 1];
        for (var n = 1; n <= count; n++)
        {
            nights[n] = int.MaxValue;
            // Smallest equally efficient batch first preserves early partial-stock work.
            for (var k = 1; k <= Math.Min(n, recipe.BatchLimit); k++)
            {
                var cost = nights[n-k] + (k * recipe.WorkPoints + 99) / 100;
                if (cost < nights[n]) { nights[n] = cost; first[n] = k; }
            }
        }
        var result = new List<int>();
        for (var n = count; n > 0; n -= first[n]) result.Add(first[n]);
        return result;
    }
    internal static Result? Plan(ProductionContractDemand demand, ProductionContractInventory inventory, ProductionContractSupplySnapshot supply, int day,int horizon=17)
    {
        var jobs = new List<Job>(); var work = new int[3]; var tanks = inventory.CopyTanks();
        var tankJobs = new Dictionary<(ProductionMachine Machine, int Tank), int>();
        foreach (var entry in demand.ProductionInputs)
        {
            var recipe = ProductionCatalog.Find(entry.Key);
            foreach (var count in Batches(recipe,entry.Value))
            {
                var job = new Job { Id=entry.Key, Count=count, Machine=(int)recipe.Machine, Nights=(recipe.WorkPoints*count+99)/100,
                    Materials=recipe.Materials.ToDictionary(x=>x.Key,x=>x.Value*count,StringComparer.Ordinal) };
                if (recipe.MetalPoints > 0)
                {
                    job.UsesTank = true;
                    var balances = tanks[recipe.Machine];
                    var key = (recipe.Machine, balances.IndexOf(balances.Max()));
                    var required = recipe.MetalPoints * count;
                    var ingots = ProductionContractInventory.AllocateIngots(balances, required);
                    // Whole-ingot batches can run in either order. A draw on accumulated
                    // liquid must wait for the latest batch that contributed a remainder.
                    if (ingots * 100 < required && tankJobs.TryGetValue(key, out var previous))
                        job.PreviousMelt = previous;
                    if (ingots * 100 > required)
                    {
                        if (tankJobs.TryGetValue(key, out previous)) job.PreviousMelt = previous;
                        tankJobs[key] = jobs.Count;
                    }
                    if (ingots > 0) job.Materials["metal_ingot"] = ingots;
                }
                jobs.Add(job); work[job.Machine] += job.Nights;
            }
        }
        if (work.Any(x=>x>horizon) || jobs.Count > horizon*3) return null;
        if (jobs.Count == 0) return new Result();
        var needed = new Dictionary<string,int>(demand.Materials,StringComparer.Ordinal);
        foreach (var stock in inventory.Materials)
            if (needed.TryGetValue(stock.Key,out var quantity)) needed[stock.Key] = Math.Max(0,quantity-stock.Value);
        var lastReceipt = day+horizon-1;
        var incoming = supply.Incoming.Where(order=>order.Quantity>0 && order.ArrivalDay<=lastReceipt && needed.ContainsKey(order.ItemId)).ToList();
        var legacyNeeded = new Dictionary<string,int>(needed,StringComparer.Ordinal);
        foreach (var order in incoming) legacyNeeded[order.ItemId] = Math.Max(0,legacyNeeded[order.ItemId]-order.Quantity);
        var lower=Enumerable.Range(0,3).Max(m=>work[m]==0?0:(inventory.MachineReadyDays.TryGetValue((ProductionMachine)m,out var busy)?busy:0)+work[m]);
        var legacyLead = ProductionCatalog.AccessDay(2);
        var firstMaterialOrder = FirstCompanyOrderDay(supply.MaterialOrders,day);
        var firstDieOrder = FirstCompanyOrderDay(supply.DieOrders,day);
        // A company with only frozen slots has no release day inside the horizon.
        var lastOrderDay = lastReceipt - ProductionSupplyRules.BasketLeadDays;
        var allowMaterialOrder = firstMaterialOrder <= lastOrderDay;
        var allowDieOrder = firstDieOrder <= lastOrderDay;
        if (!allowMaterialOrder)
        {
            var materialLots=Lots(ProductionSupplyChannel.Materials);
            if(materialLots>0)lower=Math.Max(lower,Math.Max(day,supply.MaterialBusyUntil)+materialLots*legacyLead-day+1);
        }
        if (!allowDieOrder)
        {
            var dieLots=Lots(ProductionSupplyChannel.Dies);
            if(dieLots>0)lower=Math.Max(lower,Math.Max(Math.Max(day,supply.DieBusyUntil),supply.NextDieDay)+(dieLots-1)*4+legacyLead-day+1);
        }
        if(lower>horizon)return null;
        Result? best = null;
        var uncertain=new List<(List<ProductionContractSupplyOrder> Orders,int Lower)>();
        var cuts=BuildCuts(jobs,work);
        foreach (var orders in SupplyPlans())
        {
            var release=ReleaseBound(jobs,inventory,orders,day,cuts,best==null?horizon:best.EarliestDays-1,out var independent);
            if(release>horizon||best!=null&&release>=best.EarliestDays)continue;
            var finish=independent?release:Greedy(jobs,inventory,orders,day,horizon);
            if(finish>=0&&(best==null||finish<best.EarliestDays))
                best=new Result { WorkDays=work.Max(),EarliestDays=finish,Orders=orders.OrderBy(x=>x.OrderDay).ThenBy(x=>x.ItemId,StringComparer.Ordinal).ToList() };
            if(best!=null&&best.EarliestDays==lower)return best;
            if(!independent)uncertain.Add((orders,release));
        }
        foreach(var candidate in uncertain.OrderBy(x=>x.Lower))
        {
            if(best!=null&&candidate.Lower>=best.EarliestDays)continue;
            var finish=Earliest(jobs,inventory,candidate.Orders,day,best==null?horizon:best.EarliestDays-1);
            if(finish<0)continue;
            best=new Result { WorkDays=work.Max(),EarliestDays=finish,Orders=candidate.Orders.OrderBy(x=>x.OrderDay).ThenBy(x=>x.ItemId,StringComparer.Ordinal).ToList() };
            if(finish==lower)return best;
        }
        return best;

        int Lots(ProductionSupplyChannel channel) => legacyNeeded.Where(x=>ProductionCatalog.Supply(x.Key).Channel==channel)
            .GroupBy(x=>ComponentCatalog.AmdEnabled && ProductionCatalog.CpuForDie(x.Key) is { } cpu
                ? ProductionCatalog.UnliddedCpu(cpu.Tier) : x.Key)
            .Sum(group=>(group.Sum(x=>x.Value)+ProductionCatalog.Supply(group.Key).MaximumQuantity-1)/ProductionCatalog.Supply(group.Key).MaximumQuantity);

        IEnumerable<List<ProductionContractSupplyOrder>> SupplyPlans()
        {
            var dies = LegacyOrders(legacyNeeded,ProductionSupplyChannel.Dies,supply,day,lastReceipt,legacyLead,allowDieOrder).ToArray();
            foreach (var material in LegacyOrders(legacyNeeded,ProductionSupplyChannel.Materials,supply,day,lastReceipt,legacyLead,allowMaterialOrder))
            foreach (var die in dies)
            {
                var forecast = new List<ProductionContractSupplyOrder>();
                if (CreditCompany(ProductionSupplyChannel.Materials,supply.MaterialOrders,firstMaterialOrder,material,forecast) &&
                    CreditCompany(ProductionSupplyChannel.Dies,supply.DieOrders,firstDieOrder,die,forecast))
                    yield return forecast;
            }
        }

        bool CreditCompany(ProductionSupplyChannel channel,ProductionContractCompanyOrders company,int firstOrderDay,
            List<ProductionContractSupplyOrder> legacy,List<ProductionContractSupplyOrder> forecast)
        {
            var shortfall = needed.Where(pair=>ProductionCatalog.Supply(pair.Key).Channel==channel)
                .ToDictionary(pair=>pair.Key,pair=>pair.Value,StringComparer.Ordinal);
            if (shortfall.Values.All(quantity=>quantity==0)) return true;
            var supplies = ProductionCatalog.Supplies.Where(item=>item.Channel==channel && shortfall.ContainsKey(item.ItemId)).ToArray();
            // Existing receipts win ties and later surplus never reduces player stock.
            var expected = incoming.Where(order=>shortfall.ContainsKey(order.ItemId)).Concat(legacy)
                .OrderBy(order=>order.ArrivalDay).ThenByDescending(order=>order.Existing).ToArray();
            var next = 0;
            var releases = company.ReleaseDays.Where(end=>end>firstOrderDay).ToList();
            for (var orderDay=firstOrderDay; orderDay<=lastOrderDay; orderDay++)
            {
                var arrival = orderDay+ProductionSupplyRules.BasketLeadDays;
                while (next<expected.Length && expected[next].ArrivalDay<=arrival) Credit(expected[next++]);
                if (shortfall.Values.All(quantity=>quantity==0)) return true;
                releases.RemoveAll(end=>end<=orderDay);
                if (releases.Count>=ProductionSupplyRules.MaximumPendingBaskets) continue;
                var basket = new Dictionary<string,int>(StringComparer.Ordinal);
                foreach (var item in supplies)
                {
                    var quantity=Math.Min(shortfall[item.ItemId], ProductionSupplyRules.Remaining(item,basket,true));
                    if (quantity==0) continue;
                    basket[item.ItemId] = quantity;
                    Credit(new ProductionContractSupplyOrder { ItemId=item.ItemId, Quantity=quantity,
                        OrderDay=orderDay,ArrivalDay=arrival });
                }
                releases.Add(arrival);
            }
            while (next<expected.Length) Credit(expected[next++]);
            return shortfall.Values.All(quantity=>quantity==0);

            void Credit(ProductionContractSupplyOrder order)
            {
                var quantity=Math.Min(shortfall[order.ItemId],order.Quantity);
                if (quantity==0) return;
                shortfall[order.ItemId]-=quantity;
                forecast.Add(new ProductionContractSupplyOrder { ItemId=order.ItemId, Quantity=quantity,
                    OrderDay=order.OrderDay, ArrivalDay=order.ArrivalDay, Existing=order.Existing });
            }
        }
    }

    private static int FirstCompanyOrderDay(ProductionContractCompanyOrders company,int today)
    {
        var first = Math.Max(today,company.NextOrderDay);
        var releases = company.ReleaseDays.Where(end=>end>first).ToArray();
        return releases.Length>=ProductionSupplyRules.MaximumPendingBaskets ? releases.Min() : first;
    }

    private static IEnumerable<List<ProductionContractSupplyOrder>> LegacyOrders(Dictionary<string,int> wanted,ProductionSupplyChannel channel,
        ProductionContractSupplySnapshot supply,int today,int lastReceipt,int lead,bool allowCompanyOrder)
    {
        var remaining = wanted.Where(x=>x.Value>0 && ProductionCatalog.Supply(x.Key).Channel==channel)
            .ToDictionary(x=>x.Key,x=>x.Value,StringComparer.Ordinal);
        var next = new Dictionary<string,int>(supply.MaterialNextDay,StringComparer.Ordinal);
        var path = new List<ProductionContractSupplyOrder>();
        var initial = Math.Max(today,channel==ProductionSupplyChannel.Materials?supply.MaterialBusyUntil:supply.DieBusyUntil);
        foreach (var result in Visit(initial,supply.NextDieDay)) yield return result;
        IEnumerable<List<ProductionContractSupplyOrder>> Visit(int free,int nextDie)
        {
            var complete = remaining.Values.All(quantity=>quantity==0);
            if (allowCompanyOrder || complete) yield return path.ToList();
            if (complete || free>=ProductionSupplyRules.BasketOpeningDay) yield break;
            foreach (var id in remaining.Keys.ToArray())
            {
                var left = remaining[id]; if (left==0) continue;
                var item = ProductionCatalog.Supply(id);
                if (!ProductionSupplyRules.LegacySupply(item)) continue;
                var ready = channel==ProductionSupplyChannel.Dies?nextDie:next.TryGetValue(id,out var value)?value:0;
                var orderDay = Math.Max(free,Math.Max(ready,ProductionCatalog.AccessDay(item.OpeningDay)));
                var arrival=orderDay+lead;
                if (orderDay>=ProductionSupplyRules.BasketOpeningDay || arrival>lastReceipt) continue;
                var quantity=Math.Min(left,item.MaximumQuantity);
                if (ComponentCatalog.AmdEnabled && item.Cpu != null)
                {
                    // Selecting each lead model in turn explores which die takes the last unit of a shared lot.
                    var lot = new List<ProductionContractSupplyOrder>();
                    var room = item.MaximumQuantity;
                    foreach (var key in new[] { id }.Concat(remaining.Keys.Where(key=>key!=id && ProductionCatalog.CpuForDie(key)?.Tier==item.Cpu.Tier)).ToArray())
                    {
                        var take = Math.Min(room,remaining[key]);
                        if (take == 0) continue;
                        lot.Add(new ProductionContractSupplyOrder { ItemId=key,Quantity=take,OrderDay=orderDay,ArrivalDay=arrival });
                        remaining[key] -= take;
                        room -= take;
                    }
                    path.AddRange(lot);
                    foreach (var result in Visit(arrival,orderDay+4)) yield return result;
                    path.RemoveRange(path.Count-lot.Count,lot.Count);
                    foreach (var line in lot) remaining[line.ItemId] += line.Quantity;
                    continue;
                }
                var hadNext=next.TryGetValue(id,out var before);
                remaining[id]-=quantity; next[id]=arrival+item.ReorderDays;
                path.Add(new ProductionContractSupplyOrder { ItemId=id,Quantity=quantity,OrderDay=orderDay,ArrivalDay=arrival });
                foreach (var result in Visit(arrival,channel==ProductionSupplyChannel.Dies?orderDay+4:nextDie)) yield return result;
                path.RemoveAt(path.Count-1); remaining[id]=left;
                if(hadNext)next[id]=before;else next.Remove(id);
            }
        }
    }

    private static Cuts BuildCuts(List<Job> jobs,int[] work)
    {
        var keys=jobs.SelectMany(x=>x.Materials.Keys).Distinct(StringComparer.Ordinal).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
        var result=new Cuts { Keys=keys,Work=work,Longest=new int[3],Subsets=new List<WorkSubset>[3] };
        for(var machine=0;machine<3;machine++)
        {
            var groups=jobs.Where(x=>x.Machine==machine).GroupBy(x=>x.Id+"/"+x.Count).Select(g=>(Job:g.First(),Copies:g.Count())).ToArray();
            result.Longest[machine]=groups.Select(x=>x.Job.Nights).DefaultIfEmpty(0).Max();
            var list=new List<WorkSubset>();var quantities=new int[keys.Length];
            Visit(0,0);
            result.Subsets[machine]=list.OrderByDescending(x=>x.Work).ToList();
            void Visit(int index,int effort)
            {
                if(index==groups.Length){list.Add(new WorkSubset { Work=effort,Needs=(int[])quantities.Clone() });return;}
                var group=groups[index];
                var additions=keys.Select(key=>group.Job.Materials.TryGetValue(key,out var count)?count:0).ToArray();
                for(var copies=0;copies<=group.Copies;copies++)
                {
                    Visit(index+1,effort+copies*group.Job.Nights);
                    for(var k=0;k<keys.Length;k++)quantities[k]+=additions[k];
                }
                for(var k=0;k<keys.Length;k++)quantities[k]-=additions[k]*(group.Copies+1);
            }
        }
        return result;
    }
    private static int ReleaseBound(List<Job> jobs,ProductionContractInventory inventory,List<ProductionContractSupplyOrder> orders,int today,Cuts cuts,int ceiling,out bool independent)
    {
        var initial=new Dictionary<string,int>(inventory.Materials, StringComparer.Ordinal);
        var receipts=orders.GroupBy(order => order.ItemId).ToDictionary(g=>g.Key,g=>g.OrderBy(x=>x.ArrivalDay).ToArray(),StringComparer.Ordinal);
        var totals=new Dictionary<string,int>(StringComparer.Ordinal);
        foreach(var job in jobs)foreach(var need in job.Materials)totals[need.Key]=(totals.TryGetValue(need.Key,out var old)?old:0)+need.Value;
        independent=jobs.All(job => job.PreviousMelt < 0);
        foreach(var need in totals)
        {
            var held=initial.TryGetValue(need.Key,out var value)?value:0;
            if(held>=need.Value)continue;
            if(held!=0||!receipts.TryGetValue(need.Key,out var incoming)||incoming.Length!=1||incoming[0].Quantity<need.Value)independent=false;
        }
        var release=new int[jobs.Count];
        for(var i=0;i<jobs.Count;i++)foreach(var need in jobs[i].Materials)
        {
            var held=initial.TryGetValue(need.Key,out var value)?value:0;var arrival=0;
            // On the independent path each shipment releases every job needing
            // it. Otherwise this is a relaxation that may reuse partial stock.
            var required=independent?totals[need.Key]:need.Value;
            if(held<required&&receipts.TryGetValue(need.Key,out var incoming))foreach(var order in incoming)
            {held+=order.Quantity;arrival=order.ArrivalDay-today;if(held>=required)break;}
            if(held<required)return int.MaxValue;
            release[i]=Math.Max(release[i],arrival);
        }
        var result=0;
        for(var m=0;m<3;m++)
        {
            if(!jobs.Any(x=>x.Machine==m))continue;
            var finish=inventory.MachineReadyDays.TryGetValue((ProductionMachine)m,out var ready)?ready:0;
            foreach(var i in Enumerable.Range(0,jobs.Count).Where(i=>jobs[i].Machine==m).OrderBy(i=>release[i]))finish=Math.Max(finish,release[i])+jobs[i].Nights;
            result=Math.Max(result,finish);
        }
        if(!independent)
        {
            // Before each receipt, even an otherwise unopposed machine cannot
            // start more than a resource-feasible subset. The unstarted work
            // must fit after that cut. Other machines get the same stock here,
            // so this remains a strict optimistic bound, never a greedy result.
            foreach(var cut in orders.Select(x=>x.ArrivalDay-today).Where(x=>x>0).Distinct())
            {
                var budget=cuts.Keys.Select(key=>initial.TryGetValue(key,out var held)?held:0).ToArray();
                foreach(var order in orders.Where(x=>x.ArrivalDay<today+cut))
                {var index=Array.IndexOf(cuts.Keys,order.ItemId);if(index>=0)budget[index]+=order.Quantity;}
                for(var m=0;m<3;m++)
                {
                    if(cuts.Work[m]==0)continue;
                    var ready=inventory.MachineReadyDays.TryGetValue((ProductionMachine)m,out var busy)?busy:0;
                    var time=ready>=cut?0:cut-ready+cuts.Longest[m]-1;
                    var before=0;
                    foreach(var subset in cuts.Subsets[m])
                    {
                        if(subset.Work>time)continue;
                        var fits=true;for(var k=0;k<budget.Length;k++)if(subset.Needs[k]>budget[k]){fits=false;break;}
                        if(fits){before=subset.Work;break;}
                    }
                    result=Math.Max(result,cut+cuts.Work[m]-before);
                }
                if(result>ceiling)return result;
                while(result<=ceiling&&!SharedCutPossible(cuts,budget,inventory,cut,result))result++;
                if(result>ceiling)return result;
            }
        }
        return result;
    }
    private static bool SharedCutPossible(Cuts cuts,int[] budget,ProductionContractInventory inventory,int cut,int finish)
    {
        var options=new List<WorkSubset>[3];
        for(var machine=0;machine<3;machine++)
        {
            var quota=cuts.Work[machine]==0?0:Math.Max(0,cuts.Work[machine]-(finish-cut));
            var ready=inventory.MachineReadyDays.TryGetValue((ProductionMachine)machine,out var busy)?busy:0;
            var time=ready>=cut?0:cut-ready+cuts.Longest[machine]-1;
            // A minimally qualifying subset never overshoots the quota by a
            // whole longest job: removing that job would still qualify and
            // free resources. Zero quota needs only the empty subset.
            var maximum=quota==0?0:Math.Min(time,quota+cuts.Longest[machine]-1);
            options[machine]=new List<WorkSubset>();
            foreach(var subset in cuts.Subsets[machine])
            {
                if(subset.Work<quota||subset.Work>maximum)continue;
                var fits=true;for(var k=0;k<budget.Length;k++)if(subset.Needs[k]>budget[k]){fits=false;break;}
                if(fits)options[machine].Add(subset);
            }
            if(options[machine].Count==0)return false;
        }
        var order=Enumerable.Range(0,3).OrderBy(m=>options[m].Count).ToArray();
        var available=(int[])budget.Clone();return Visit(0);
        bool Visit(int index)
        {
            if(index==3)return true;
            foreach(var subset in options[order[index]])
            {
                var fits=true;for(var k=0;k<available.Length;k++)if(subset.Needs[k]>available[k]){fits=false;break;}
                if(!fits)continue;
                for(var k=0;k<available.Length;k++)available[k]-=subset.Needs[k];
                if(Visit(index+1))return true;
                for(var k=0;k<available.Length;k++)available[k]+=subset.Needs[k];
            }
            return false;
        }
    }
    private static int Greedy(List<Job> jobs,ProductionContractInventory inventory,List<ProductionContractSupplyOrder> orders,int today,int horizon)
    {
        var resources=new Dictionary<string,int>(inventory.Materials, StringComparer.Ordinal);var started=new bool[jobs.Count];
        var finish=Enumerable.Range(0,3).Select(m=>!jobs.Any(x=>x.Machine==m)?0:inventory.MachineReadyDays.TryGetValue((ProductionMachine)m,out var busy)?busy:0).ToArray();
        for(var day=0;day<=horizon;day++)
        {
            foreach(var order in orders.Where(x=>x.ArrivalDay==today+day))
            {var key=order.ItemId;resources[key]=(resources.TryGetValue(key,out var old)?old:0)+order.Quantity;}
            if(started.All(x=>x)&&finish.All(x=>x<=day))return day;
            for(var m=0;m<3;m++)
            {
                if(finish[m]>day)continue;
                var index=Enumerable.Range(0,jobs.Count).Where(i=>!started[i]&&jobs[i].Machine==m&&(jobs[i].PreviousMelt<0||started[jobs[i].PreviousMelt])&&jobs[i].Materials.All(x=>resources.TryGetValue(x.Key,out var count)&&count>=x.Value))
                    .OrderByDescending(i=>jobs[i].Nights).DefaultIfEmpty(-1).First();
                if(index<0)continue;
                foreach(var need in jobs[index].Materials)resources[need.Key]-=need.Value;
                started[index]=true;finish[m]=day+jobs[index].Nights;
            }
        }
        return -1;
    }
    private static int Earliest(List<Job> jobs,ProductionContractInventory inventory,List<ProductionContractSupplyOrder> orders,int today,int horizon)
    {
        var resources=new Dictionary<string,int>(inventory.Materials, StringComparer.Ordinal);
        var ready=Enumerable.Range(0,3).Select(x=>!jobs.Any(j=>j.Machine==x)?0:inventory.MachineReadyDays.TryGetValue((ProductionMachine)x,out var day)?Math.Max(0,day):0).ToArray();
        var states=new HashSet<State>{new(0,ready[0],ready[1],ready[2])}; var all=(1UL<<jobs.Count)-1;
        var remainingWork=new Dictionary<ulong,int[]>();
        var lastReceipt=orders.Select(x=>x.ArrivalDay-today).DefaultIfEmpty(0).Max();
        for(var day=0;day<=horizon;day++)
        {
            foreach(var receipt in orders.Where(x=>x.ArrivalDay==today+day))
            {
                var key=receipt.ItemId;var count=receipt.Quantity;
                resources[key]=(resources.TryGetValue(key,out var previous)?previous:0)+count;
            }
            var next=new HashSet<State>();
            var tail=int.MaxValue;
            foreach(var state in states)
            {
                if(state.Started==all&&state.Former<=day&&state.Mill<=day&&state.Chip<=day)return day;
                if(!remainingWork.TryGetValue(state.Started,out var remaining))
                {
                    remaining=new int[3];
                    for(var i=0;i<jobs.Count;i++)if((state.Started&(1UL<<i))==0)remaining[jobs[i].Machine]+=jobs[i].Nights;
                    remainingWork[state.Started]=remaining;
                }
                var earliestEnd=0;
                for(var m=0;m<3;m++)earliestEnd=Math.Max(earliestEnd,Math.Max(day,state.Finish(m))+remaining[m]);
                if(earliestEnd>horizon)continue;
                if(day>=lastReceipt)
                {
                    tail=Math.Min(tail,earliestEnd);continue;
                }
                var available=new Dictionary<string,int>(resources,StringComparer.Ordinal);
                for(var i=0;i<jobs.Count;i++)if((state.Started&(1UL<<i))!=0)
                    foreach(var need in jobs[i].Materials)available[need.Key]=(available.TryGetValue(need.Key,out var count)?count:0)-need.Value;
                Expand(state,0);
                void Expand(State value,int machine)
                {
                    if(machine==3){next.Add(value with { Former=value.Former<=day+1?0:value.Former,Mill=value.Mill<=day+1?0:value.Mill,Chip=value.Chip<=day+1?0:value.Chip });return;}
                    Expand(value,machine+1); // Waiting can preserve scarce stock for a long batch.
                    if(value.Finish(machine)>day)return;
                    var seen=new HashSet<string>(StringComparer.Ordinal);
                    for(var i=0;i<jobs.Count;i++)
                    {
                        var job=jobs[i];
                        if(job.Machine!=machine||(value.Started&(1UL<<i))!=0||
                            (job.PreviousMelt>=0&&(value.Started&(1UL<<job.PreviousMelt))==0)||
                            (!job.UsesTank && !seen.Add(job.Id+"/"+job.Count))||
                            job.Materials.Any(x=>!available.TryGetValue(x.Key,out var quantity)||quantity<x.Value))continue;
                        foreach(var need in job.Materials)available[need.Key]-=need.Value;
                        Expand(value.Start(i,job,day),machine+1);
                        foreach(var need in job.Materials)available[need.Key]+=need.Value;
                    }
                }
            }
            if(tail!=int.MaxValue)return tail<=horizon?tail:-1;
            states=next;
        }
        return -1;
    }
}
