using System;
using System.Collections.Generic;

namespace PCExpansion;

// One driver owns temporary quote admission. Event definitions and active
// StoreEvents remain native; this module never writes an item's stored value.
internal sealed class MarketQuoteRuntime
{
    internal sealed class QuoteScope
    {
        internal readonly MarketQuoteRuntime Owner;
        internal readonly GameItem Item;
        internal readonly UiReference Key;
        internal readonly bool Entered, IsCase, Assembled;
        internal readonly MarketPricing.PartKind Kind;
        internal QuoteScope(MarketQuoteRuntime owner, GameItem item, bool entered, bool isCase,
            bool assembled, MarketPricing.PartKind kind)
        { Owner = owner; Item = item; Key = item.ReferenceKey(); Entered = entered;
          IsCase = isCase; Assembled = assembled; Kind = kind; }
    }
    internal sealed class LabelScope
    {
        internal readonly MarketQuoteRuntime Owner;
        internal readonly GameItem Item;
        internal ItemFeature? Feature;
        internal LabelScope(MarketQuoteRuntime owner, GameItem item) { Owner = owner; Item = item; }
    }
    private readonly List<LabelScope> labels = new();
    private readonly WorkroomDriver driver;
    private readonly HashSet<UiReference> quoting = new();
    internal MarketQuoteRuntime(WorkroomDriver driver) => this.driver = driver;

    internal QuoteScope? Enter(GameItem item)
    {
        var isCase = ComputerCase.IsCase(item);
        var assembled = isCase || item.IsTag(WorkroomMachineAssembly.Tag);
        var spec = isCase ? null : ComponentCatalog.Find(Core.Clean(item.identifier));
        var kind = spec == null ? MarketPricing.PartKind.Other : Kind(spec.Owner.Tag);
        if (!assembled && kind == MarketPricing.PartKind.Other) return null;
        return new QuoteScope(this, item, assembled && quoting.Add(item.ReferenceKey()), isCase, assembled, kind);
    }
    internal void Finish(QuoteScope scope)
    {
        if (scope.Entered) quoting.Remove(scope.Key);
    }
    internal static MarketPricing.PartKind Kind(string tag) => tag switch
    {
        ComponentCatalog.CpuTag => MarketPricing.PartKind.Cpu,
        ComponentCatalog.GpuTag => MarketPricing.PartKind.Gpu,
        ComponentCatalog.RamTag => MarketPricing.PartKind.Ram,
        _ => MarketPricing.PartKind.Other
    };
    internal static MarketPricing.Part[] Parts(IEnumerable<CaseEconomy.PartRecord> records)
    {
        var parts = new List<MarketPricing.Part>();
        foreach (var part in records)
        {
            var kind = Kind(part.TypeTag);
            if (kind == MarketPricing.PartKind.Other) continue;
            var type = Array.Find(ComponentCatalog.All, candidate => candidate.Tag == part.TypeTag);
            if (type != null)
                parts.Add(new MarketPricing.Part(kind, part.Value ?? ComponentCatalog.ValueFor(type, part.Tier, part.Broken)));
        }
        return parts.ToArray();
    }

    internal long Complete(QuoteScope scope, long nativeValue, bool includeEvents, bool playerSale)
    {
        var item = scope.Item;
        var effects = driver.CollectionEffects.Current;
        var sale = playerSale && effects.Ready &&
            (effects.Benefits.CpuSaleBonusPercent != 0 || effects.Benefits.GpuSaleBonusPercent != 0) &&
            GeneralHelper.IsItemOwned(item)
                ? new MarketPricing.SaleBonus(effects.Benefits.CpuSaleBonusPercent, effects.Benefits.GpuSaleBonusPercent)
                : default;
        var value = nativeValue;
        var machine = scope.Entered && includeEvents && value > 0 ? WorkroomMachineFacts.Read(item) : null;
        var validMachine = machine != null && machine.Value > 0 && item.unitValue == machine.Value;
        var isCase = validMachine && (scope.IsCase || ServerRoomHardware.IsHardware(item));
        var conditions = includeEvents && (validMachine || scope.Kind is MarketPricing.PartKind.Gpu or MarketPricing.PartKind.Ram)
            ? MarketEventCatalog.ReadConditions(isCase) : default;
        if (includeEvents && !scope.IsCase && scope.Kind != MarketPricing.PartKind.Other)
            value = MarketPricing.Loose(value, scope.Kind, conditions);
        if (validMachine && (conditions.Ai || conditions.Crypto || sale.CpuPercent != 0 || sale.GpuPercent != 0))
            value = MarketPricing.Assembly(value, machine!.Value, Parts(machine.Parts), isCase, conditions, sale);
        if ((sale.CpuPercent != 0 || sale.GpuPercent != 0) && !scope.Assembled && value > 0)
            value = MarketPricing.LooseSale(value, scope.Kind, sale);
        return value;
    }

    internal LabelScope BeginLabel(GameItem item)
    {
        var scope = new LabelScope(this, item);
        labels.Add(scope);
        return scope;
    }
    internal void FinishLabel(LabelScope scope)
    {
        if (scope.Feature != null)
        {
            scope.Item.RemoveItemFeature(scope.Feature);
            scope.Feature = null;
        }
        labels.Remove(scope);
    }
    internal void Release()
    {
        quoting.Clear();
        var failures = new List<Exception>();
        foreach (var scope in labels.ToArray())
            try { FinishLabel(scope); }
            catch (Exception error) { failures.Add(error); }
        if (failures.Count > 0) throw new AggregateException("行情临时说明尚未清理。", failures);
    }
}
