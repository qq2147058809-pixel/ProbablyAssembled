using System.Linq;
using PCExpansion.Logic.Workroom;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace PCExpansion;

// One driver owns temporary quote admission. Event definitions and active
// StoreEvents remain native; this module never writes an item's stored value.
internal sealed partial class MarketQuoteRuntime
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
    private sealed record GraphicsQuote(string Identifier, int Identity, string Raw, long Value, decimal ProcurementValue);
    // Weak keys retain facts only while the native item is alive. This driver's
    // session owns the table; raw composition text detects external tag edits.
    private ConditionalWeakTable<GameItem, GraphicsQuote> graphicsQuotes = new();
    private WorkroomStorageState? graphicsState;
    private long graphicsEpoch = -1;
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
    internal bool TryCompose(GameItem item, long totalBaseValue, long innateMult, long marketMult, double finalFactor,
        int miscValue, int marketScaledValue, out long result)
    {
        result = 0;
        if (TryComposeProcurement(item, finalFactor, out result)) return true;
        var isCase = ComputerCase.IsCase(item);
        var assembled = isCase || item.IsTag(WorkroomMachineAssembly.Tag);
        var spec = ComponentCatalog.Find(Core.Clean(item.identifier));
        var kind = spec == null ? MarketPricing.PartKind.Other : Kind(spec.Owner.Tag);
        if (!assembled && kind == MarketPricing.PartKind.Other) return false;
        var value = totalBaseValue;
        if (GeneralHelper.IsItemOwned(item))
        {
            if (assembled && WorkroomMachineFacts.Read(item) is { } machine)
                value = checked(value - machine.Value + machine.SaleValue);
            else if (kind == MarketPricing.PartKind.Gpu && GraphicsValue(item) is { } graphics)
                value = checked(value - item.unitValue + graphics);
        }
        var percent = isCase ? MachineAssessment.BonusPercent(CaseEconomy.MachineLabel(item)) : 0;
        if (value == totalBaseValue && percent == 0) return false;
        var profile = isCase ? item.FindItemFeatureByID(CaseEconomy.MachinePriceFeatureId) : null;
        if (profile != null && !profile.isDisabled)
            finalFactor /= 1 + profile.GetCurrentValueMod() / 100.0;
        var innate = Math.Max(0, value * (1.0 + innateMult / 100.0));
        var market = Math.Max(0, 1.0 + marketMult / 100.0);
        result = (long)Math.Ceiling(((innate + marketScaledValue) * market + miscValue) *
            finalFactor * (1 + percent / 100.0));
        return true;
    }
    private long? GraphicsValue(GameItem item) => CompositionValue(item)?.Value;

    private GraphicsQuote? CompositionValue(GameItem item)
    {
        var state = driver.Storage.State;
        if (!ReferenceEquals(graphicsState, state) || graphicsEpoch != state.Epoch)
        {
            graphicsQuotes = new(); graphicsState = state; graphicsEpoch = state.Epoch;
        }
        if (!item.IsTag(WorkroomComponentParts.CompositionTag))
        { graphicsQuotes.Remove(item); return null; }
        var raw = item.state.GetTag(WorkroomComponentParts.CompositionTag).valueString;
        if (graphicsQuotes.TryGetValue(item, out var cached) && cached.Identifier == item.identifier &&
            cached.Identity == item.uniqueId && string.Equals(cached.Raw, raw, StringComparison.Ordinal))
            return cached;
        // Keep the full existing decoder and validation on a miss. A changed or
        // invalid envelope cannot reuse a previous successful calculation.
        graphicsQuotes.Remove(item);
        var parts = WorkroomComponentParts.ReadComposition(item)!;
        var facts = ComponentFacts.Parts(parts);
        var value = ComponentAssembly.GraphicsQuote(facts);
        var quote = new GraphicsQuote(item.identifier, item.uniqueId, raw, value, ProcurementPricing.CompositionBase(facts, value));
        graphicsQuotes.Add(item, quote);
        return quote;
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
        // Supplier P already excludes market events and collection sale effects.
        // Once owned, the same item immediately follows the unchanged sale path.
        if (IsProcurement(item)) return nativeValue;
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
        {
            var playerOwned = GeneralHelper.IsItemOwned(item);
            value = MarketPricing.Assembly(value, playerOwned ? machine!.SaleValue : machine!.Value,
                Parts(playerOwned ? machine.SaleParts : machine.Parts), isCase, conditions, sale);
        }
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
        graphicsQuotes = new(); graphicsState = null; graphicsEpoch = -1;
        var failures = new List<Exception>();
        foreach (var scope in labels.ToArray())
            try { FinishLabel(scope); }
            catch (Exception error) { failures.Add(error); }
        if (failures.Count > 0) throw new AggregateException("行情临时说明尚未清理。", failures);
    }
}
