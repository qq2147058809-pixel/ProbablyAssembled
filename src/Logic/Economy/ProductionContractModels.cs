using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

internal enum ProductionContractChannel { Factory, Enterprise }
internal enum ProductionContractKind { Part, Whole, Computer }

// These are frozen offer facts, embedded by the procurement transaction owner.
internal sealed class ProductionContractSpec
{
    public ProductionContractKind Kind;
    public string Family = "", RecipeId = "", Template = "";
    public int Tier, CpuTier, GpuTier, MinimumRamGB, MinimumStorageGB, MinimumVramGB;
}
internal sealed class ProductionContractSupplyOrder
{
    public string ItemId = "";
    public int Quantity, OrderDay, ArrivalDay;
    public bool Existing;
}
internal sealed class ProductionContractOffer
{
    public ProductionContractSpec Spec = new();
    public int Quantity, OfferDay, DueDay, WorkDays, EarliestDays, AvailableCount;
    public long UnitPrice, Bonus;
    public Dictionary<string, int> Inputs = new(StringComparer.Ordinal);
    public List<ProductionContractSupplyOrder> RequiredOrders = new();
}
internal sealed class ProductionContractItemFacts
{
    public int NativeId, Tier, CpuTier, RamGB, StorageGB, VramGB, WorkingWatts;
    public bool AssembledBoard;
    public string Family = "", RecipeId = "", ModelId = "";
    public bool Eligible = true, Intact = true, Computer, Complete = true, PowerSufficient = true;
    public List<ProductionContractItemFacts> Components = new();
}
internal sealed class ProductionContractInventory
{
    internal readonly List<ProductionContractItemFacts> Items = new();
    internal readonly Dictionary<string, int> Materials = new(StringComparer.Ordinal);
    internal readonly List<int> MetalBalances = new();
    internal readonly List<int> MillMetalBalances = new();

    // Forecast each machine's tank independently. Allocate whole normal-purity ingots
    // per batch and carry the unused liquid forward on that same machine.
    internal Dictionary<ProductionMachine, List<int>> CopyTanks() => new()
    {
        [ProductionMachine.CaseFormer] = MetalBalances.Count == 0 ? new List<int> { 0 } : new List<int>(MetalBalances),
        [ProductionMachine.PartsMill] = MillMetalBalances.Count == 0 ? new List<int> { 0 } : new List<int>(MillMetalBalances)
    };

    internal static int AllocateIngots(List<int> tanks, int millilitres)
    {
        var slot = tanks.IndexOf(tanks.Max());
        var missing = Math.Max(0L, (long)millilitres - tanks[slot]);
        var ingots = checked((int)((missing + 99) / 100));
        tanks[slot] = checked((int)((long)tanks[slot] + ingots * 100L - millilitres));
        return ingots;
    }
    internal readonly Dictionary<ProductionMachine, int> MachineReadyDays = new();
}
internal sealed class ProductionContractSupplySnapshot
{
    internal int MaterialBusyUntil, DieBusyUntil, NextDieDay;
    internal readonly ProductionContractCompanyOrders MaterialOrders = new(), DieOrders = new();
    internal readonly Dictionary<string, int> MaterialNextDay = new(StringComparer.Ordinal);
    internal readonly List<ProductionContractSupplyOrder> Incoming = new();
}
internal sealed class ProductionContractCompanyOrders
{
    internal int NextOrderDay = ProductionSupplyRules.BasketOpeningDay;
    internal readonly List<int> ReleaseDays = new();
}

internal sealed class ProductionContractDemand
{
    internal readonly Dictionary<string, int> GoodParts = new(StringComparer.Ordinal);
    internal readonly Dictionary<string, int> ProductionInputs = new(StringComparer.Ordinal);
    internal readonly Dictionary<string, int> Materials = new(StringComparer.Ordinal);
    internal int AvailableCount;
}
