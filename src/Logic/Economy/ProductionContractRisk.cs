using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

internal static class ProductionContractRisk
{
    internal sealed class Component
    {
        internal readonly ProductionRecipe Recipe;
        internal readonly int Inputs, PerUnit;
        internal Component(string id,int inputs,int perUnit=1){Recipe=ProductionCatalog.Find(id);Inputs=inputs;PerUnit=perUnit;}
    }
    internal sealed class Result
    {
        internal long Cost, FullRevenue, FullProfit, ExpectedRevenue, ExpectedProfit;
        internal int FullPercent;
        internal bool Risk;
        internal double FullProbability;
        internal readonly Dictionary<ProductionMachine,int> Nights=new();
    }
    internal static Result Evaluate(int quantity,long unit,long bonus,params Component[] components)
    {
        if(quantity<1||unit<0||bonus<0||components.Length==0||components.Any(x=>x.Inputs<1||x.PerUnit<1))throw new ArgumentOutOfRangeException(nameof(quantity));
        var result=new Result();
        foreach(var component in components)
        {
            var recipe=component.Recipe;
            var nights=ProductionContractSchedule.Batches(recipe,component.Inputs).Sum(count=>(recipe.WorkPoints*count+99)/100);
            result.Nights[recipe.Machine]=(result.Nights.TryGetValue(recipe.Machine,out var old)?old:0)+nights;
            result.Cost=checked(result.Cost+recipe.UnitCost*component.Inputs);
        }
        foreach(var machine in result.Nights) result.Cost=checked(result.Cost+machine.Value*(machine.Key==ProductionMachine.CaseFormer?27:machine.Key==ProductionMachine.PartsMill?36:48));
        var tails=components.Select(c=>Tail(c.Inputs,c.Recipe.BaseYieldPercent/100d)).ToArray();
        double expected=0,full=0;
        for(var count=1;count<=quantity;count++)
        {
            double probability=1;
            for(var i=0;i<components.Length;i++)
            {
                var need=count*components[i].PerUnit;
                probability*=need>=tails[i].Length?0:tails[i][need];
            }
            expected+=probability;
            if(count==quantity)full=probability;
        }
        result.FullProbability=full;result.FullPercent=(int)Math.Ceiling(full*100);
        result.Risk=components.Any(x=>x.Recipe.BaseYieldPercent<100)||full<1;
        result.FullRevenue=checked(quantity*unit+bonus);result.FullProfit=result.FullRevenue-result.Cost;
        result.ExpectedRevenue=checked((long)Math.Ceiling(expected*unit+full*bonus));result.ExpectedProfit=result.ExpectedRevenue-result.Cost;
        return result;
    }
    private static double[] Tail(int trials,double p)
    {
        var probabilities=new double[trials+1];probabilities[0]=1;
        for(var trial=0;trial<trials;trial++)for(var k=trial+1;k>=0;k--)
            probabilities[k]=(k<=trial?probabilities[k]*(1-p):0)+(k>0?probabilities[k-1]*p:0);
        var result=new double[trials+1];double total=0;
        for(var k=trials;k>=0;k--){total+=probabilities[k];result[k]=Math.Min(1,total);}
        return result;
    }
}
