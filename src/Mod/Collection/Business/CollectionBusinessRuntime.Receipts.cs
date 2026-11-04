using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using PCExpansion.FormalR02;
using PCExpansion.Logic.Collection;

namespace PCExpansion;

internal sealed partial class CollectionBusinessRuntime
{
    internal sealed class TradeScope
    {
        internal readonly CollectionBusinessRuntime Runtime;
        internal readonly CollectionBusinessContext Context;
        internal readonly StoreClient? Client;
        internal readonly int Cash, Day;
        internal readonly bool Buy;
        internal readonly string Visit;
        internal readonly TradeScope? Parent;
        internal long ChildrenDelta;
        internal int Amount, Id, Tier;
        internal UiReference Item;
        internal GameItem? Bought;
        internal bool Callback, Conflict, Computer, NpcConflict;
        internal readonly NpcStoriesRuntime? Stories;
        internal TradeScope(CollectionBusinessRuntime runtime, CollectionBusinessContext context, StoreClient? client,
            int cash, int day, bool buy, string visit, TradeScope? parent)
        { Runtime = runtime; Context = context; Client = client; Cash = cash; Day = day; Buy = buy; Visit = visit; Parent = parent; Stories=WorkroomDriver.Current?.NpcStories; }
    }
    internal sealed class ScavengeScope
    {
        internal readonly CollectionBusinessRuntime Runtime;
        internal readonly CollectionBusinessContext Context;
        internal readonly int Day;
        internal readonly string Token = Guid.NewGuid().ToString("N");
        internal readonly HashSet<UiReference> Generated = new();
        internal readonly ScavengeScope? Parent;
        internal bool Received;
        internal ScavengeScope(CollectionBusinessRuntime runtime, CollectionBusinessContext context, int day, ScavengeScope? parent)
        { Runtime = runtime; Context = context; Day = day; Parent = parent; }
    }
    internal sealed class Acceptance
    {
        internal readonly CollectionBusinessRuntime Runtime;
        internal readonly CollectionBusinessContext Context;
        internal readonly ScavengeScope? Scope;
        internal readonly int Requested;
        internal readonly bool Scavenged, Box;
        internal Acceptance(CollectionBusinessRuntime runtime, CollectionBusinessContext context, ScavengeScope? scope,
            int requested, bool scavenged, bool box)
        { Runtime = runtime; Context = context; Scope = scope; Requested = requested; Scavenged = scavenged; Box = box; }
    }
    private enum ReceiptKind { Box, Sale, Scavenge }
    private sealed class Receipt
    {
        internal readonly CollectionBusinessContext Context;
        internal readonly ReceiptKind Kind;
        internal readonly int Id, Tier, Day;
        internal readonly string Source;
        internal readonly bool Computer;
        internal Receipt(CollectionBusinessContext context, ReceiptKind kind, int id, int tier, int day, string source, bool computer = false)
        { Context = context; Kind = kind; Id = id; Tier = tier; Day = day; Source = source; Computer = computer; }
    }
    private sealed class ReceiptFault
    {
        internal readonly CollectionBusinessContext Context;
        internal readonly object Scope;
        internal readonly Exception Error;
        internal ReceiptFault(CollectionBusinessContext context, object scope, Exception error) { Context = context; Scope = scope; Error = error; }
    }
    private readonly Queue<Receipt> receipts = new();
    private TradeScope? trade;
    private ScavengeScope? scavenging;
    private ReceiptFault? unresolvedReceipt;
    private bool draining;
    private bool NativeAdmission(Action enter)
    {
        if (!OwnerCurrent() || executing) return false;
        if (!BeforeSave() || Pending || adapter.Rewards.Pending) return false;
        // Install the scope while the actual storage lease still excludes other
        // commands. Its retained scope protects the later native method body.
        return Run(enter) == CollectionBusinessOutcome.Committed && !lastRunFaulted;
    }
    internal bool BeginTrade(PlayerStore store, MethodBase method, out TradeScope? scope)
    {
        scope = null;
        if (trade != null)
        {
            // A real nested native trade belongs to the existing parent scope,
            // whose pending barrier would reject an ordinary new admission.
            if (executing || publication != null || payment != null || scavenging != null ||
                unresolvedReceipt != null || !adapter.IsCurrent(trade.Context)) return false;
            scope = CaptureTrade(store, method);
            if (scope == null) return false;
            trade = scope; return true;
        }
        TradeScope? next = null;
        var admitted = NativeAdmission(() =>
        {
            next = CaptureTrade(store, method);
            if (next == null) return;
            trade = next;
            outcome = CollectionBusinessOutcome.Committed;
        });
        if (admitted && next != null && ReferenceEquals(trade, next) && adapter.IsCurrent(next.Context))
        { scope = next; return true; }
        // The outer native body has not run. Only discard this exact new scope,
        // including a lease-finally failure; never replace somebody else's owner.
        if (next != null && ReferenceEquals(trade, next)) trade = next.Parent;
        return false;
    }
    private TradeScope? CaptureTrade(PlayerStore store, MethodBase method)
    {
        var context = adapter.ReadContext();
        if (context == null || !ReferenceEquals(context.Owner, store)) return null;
        var client = adapter.Client(context);
        var visit = Core.Clean(client?.identifier) == "foodBuyer" ? FoodVisit(client!) : "";
        var cash = adapter.Cash(context);
        var day = adapter.Day;
        if (!adapter.IsCurrent(context)) return null;
        return new TradeScope(this, context, client, cash, day,
            method.Name != nameof(PlayerStore.SellItem), visit, trade);
    }
    internal void EndTrade(TradeScope scope, Exception? error)
    {
        long? ownDelta=null;
        try
        {
            if (!ReferenceEquals(trade, scope) || !adapter.IsCurrent(scope.Context)) throw new InvalidOperationException("收藏成交原会话或嵌套作用域变化。");
            var delta = (long)adapter.Cash(scope.Context) - scope.Cash;
            if (scope.Parent != null) scope.Parent.ChildrenDelta += delta;
            ownDelta=delta-scope.ChildrenDelta;
            var paid = scope.Buy ? -ownDelta.Value : ownDelta.Value;
            var tracked = scope.Computer || scope.Visit.Length != 0 || scope.Tier >= 4;
            if (tracked && scope.Callback && !scope.Conflict && scope.Amount > 0 && paid == scope.Amount)
            {
                if (!scope.Buy)
                {
                    if (scope.Bought == null || GeneralHelper.IsItemOwned(scope.Bought))
                        throw new InvalidOperationException("收款后出售实物仍归玩家。");
                    Enqueue(new Receipt(scope.Context, ReceiptKind.Sale, scope.Id, 0, scope.Day, scope.Visit, scope.Computer));
                }
                else if (scope.Bought is { } item && IsBox(item) && item.parentInventory != null &&
                    WorkroomStorage.Contains(item.parentInventory, item) && GeneralHelper.IsItemOwned(item))
                    Enqueue(new Receipt(scope.Context, ReceiptKind.Box, scope.Id, scope.Tier, scope.Day, ""));
            }
            else if (tracked && paid != 0) throw new InvalidOperationException("收藏成交回调与即时现金变化不一致。");
        }
        catch (Exception failure)
        { unresolvedReceipt = new ReceiptFault(scope.Context, scope, failure); adapter.Report("trade-readback", failure); }
        finally { trade = scope.Parent; Drain(); }
        // NPC publication failures belong to the original story owner. They must
        // never enter the collection receipt catch or widen its tracked predicate.
        if (ownDelta.HasValue)
            scope.Stories?.ObserveTrade(scope.Context.Owner,scope.Client,scope.Buy,scope.Amount,
                scope.Callback,scope.Conflict || scope.NpcConflict,ownDelta.Value);
    }
    internal void BoughtCallback(PlayerStore store, GameItem item, int amount)
    {
        var scope = trade;
        if (scope == null || !scope.Buy || !ReferenceEquals(scope.Context.Owner, store) || item == null) return;
        scope.NpcConflict |= scope.Context.Owner.currentClientInstance?.GetClientBlueprint()?.ReferenceKey() != scope.Client?.ReferenceKey();
        TradeCallback(scope, item, amount); scope.Bought = item; scope.Tier = IsBox(item) ? CaseUnboxing.TierOf(item) : 0;
    }
    internal void SoldCallback(StoreClient client, GameItem item, int amount)
    {
        var scope = trade;
        if (scope == null || scope.Buy || scope.Client?.ReferenceKey() != client.ReferenceKey() || item == null) return;
        TradeCallback(scope, item, amount); scope.Bought = item;
        var machine = WorkroomMachineAssembly.Read(item);
        scope.Computer = machine?.Kind == WorkroomMachineAssembly.Case && WorkroomMachineAssembly.Assess(machine).AllowsTierRange(4, 5);
    }
    private static void TradeCallback(TradeScope scope, GameItem item, int amount)
    {
        if (scope.Callback && (scope.Item != item.ReferenceKey() || scope.Amount != amount)) scope.Conflict = true;
        scope.Callback = true; scope.Item = item.ReferenceKey(); scope.Id = item.uniqueId; scope.Amount = amount;
    }
    private static string FoodVisit(StoreClient client)
    {
        const string prefix = "PCREPAIR_COLLECTION_FOOD_VISIT:";
        var visits = client.tag?.Where(tag => tag.StartsWith(prefix, StringComparison.Ordinal)).Select(tag => tag.Substring(prefix.Length)).ToArray() ?? Array.Empty<string>();
        if (visits.Length > 1) throw new InvalidOperationException("食物买家访问凭据冲突。");
        if (visits.Length == 1) return visits[0];
        var visit = Guid.NewGuid().ToString("N"); client.AddTag(prefix + visit);
        if (!client.IsTag(prefix + visit)) throw new InvalidOperationException("食物访问凭据写入未确认。");
        return visit;
    }
    internal ScavengeScope? BeginScavenge()
    {
        ScavengeScope? next = null;
        var admitted = NativeAdmission(() =>
        {
            var context = adapter.ReadContext(); if (context == null) return;
            var day = adapter.Day;
            if (!adapter.IsCurrent(context)) return;
            next = new ScavengeScope(this, context, day, scavenging);
            scavenging = next;
            outcome = CollectionBusinessOutcome.Committed;
        });
        if (admitted && next != null && ReferenceEquals(scavenging, next) && adapter.IsCurrent(next.Context)) return next;
        if (next != null && ReferenceEquals(scavenging, next)) scavenging = next.Parent;
        return null;
    }
    internal void Generated(IEnumerable<GameItem> items)
    { if (scavenging != null) foreach (var item in items) if (item != null) scavenging.Generated.Add(item.ReferenceKey()); }
    internal void EndScavenge(ScavengeScope scope, Exception? error)
    {
        try
        {
            if (!ReferenceEquals(scavenging, scope) || !adapter.IsCurrent(scope.Context)) throw new InvalidOperationException("拾荒原会话或作用域变化。");
            if (error != null && !scope.Received) throw new InvalidOperationException("拾荒异常且未确认接收结果。", error);
            if (scope.Received) Enqueue(new Receipt(scope.Context, ReceiptKind.Scavenge, 0, 0, scope.Day, scope.Token));
        }
        catch (Exception failure)
        { unresolvedReceipt = new ReceiptFault(scope.Context, scope, failure); adapter.Report("scavenge-readback", failure); }
        finally { scavenging = scope.Parent; Drain(); }
    }
    internal Acceptance? BeforeAccept(GraphNodeStorage destination, GameItem item, int count)
    {
        if (ItemSetup.Restoring || destination == null || item == null || !OwnerCurrent()) return null;
        var generated = scavenging?.Generated.Contains(item.ReferenceKey()) == true &&
            EmporiumEntry.Instance?.afterhourInventory?.ReferenceKey() == destination.ReferenceKey();
        var box = IsBox(item);
        if (!generated && (!box || item.parentInventory != null && GeneralHelper.IsItemOwned(item))) return null;
        var requested = count < 0 ? item.unitCount : count;
        var context = adapter.ReadContext();
        return requested > 0 && context != null ? new Acceptance(this, context, scavenging, requested, generated, box) : null;
    }
    internal void AfterAccept(Acceptance acceptance, GameItem item, int remaining, Exception? error)
    {
        try
        {
            if (!adapter.IsCurrent(acceptance.Context) || !OwnerCurrent() ||
                !ReferenceEquals(scavenging, acceptance.Scope)) return;
            if (error != null)
            {
                if (item.parentInventory == null || !WorkroomStorage.Contains(item.parentInventory, item) || !GeneralHelper.IsItemOwned(item))
                    throw new InvalidOperationException("原生接收异常且归属未确认。", error);
                if (acceptance.Scavenged && acceptance.Scope != null) acceptance.Scope.Received = true;
                if (acceptance.Box) Acquired(item, acceptance.Context);
                return;
            }
            if (remaining < 0 || remaining > acceptance.Requested) throw new InvalidOperationException("原生接收剩余数量无效。");
            if (remaining == acceptance.Requested) return;
            if (acceptance.Scavenged && acceptance.Scope != null) acceptance.Scope.Received = true;
            if (acceptance.Box) Acquired(item, acceptance.Context);
        }
        catch (Exception failure)
        {
            unresolvedReceipt = new ReceiptFault(acceptance.Context, acceptance, failure);
            adapter.Report("native-accept", failure);
        }
    }
    internal static bool IsBox(GameItem item) => ComponentCatalog.Find(Core.Clean(item.identifier)) is { Owner.IsCase: true, Tier: 4 or 5 } &&
        item.IsTag(CaseUnboxing.LockedTagName) && !item.IsTag(WorkroomMachineAssembly.Tag);
    internal void Acquired(GameItem item, CollectionBusinessContext context)
    {
        if (!OwnerCurrent() || !adapter.IsCurrent(context)) return;
        if (ItemSetup.Restoring || item == null || !IsBox(item) || trade != null ||
            item.parentInventory == null || !WorkroomStorage.Contains(item.parentInventory, item) || !GeneralHelper.IsItemOwned(item)) return;
        if (Current.Ledger.Progress.Boxes.ContainsKey(item.uniqueId)) return;
        Enqueue(new Receipt(context, ReceiptKind.Box, item.uniqueId, CaseUnboxing.TierOf(item), adapter.Day, ""));
    }
    private void Enqueue(Receipt receipt)
    {
        receipts.Enqueue(receipt);
        Drain();
        Present(adapter.Wake);
    }
    internal void Drain()
    {
        if (draining || executing || publication != null || payment != null || trade != null || scavenging != null ||
            unresolvedReceipt != null || !OwnerCurrent()) return;
        draining = true;
        try
        {
            while (receipts.Count != 0)
            {
                var batch = receipts.ToArray(); var context = batch[0].Context;
                Run(() =>
                {
                    foreach (var receipt in batch) adapter.RequireCurrent(receipt.Context);
                    var ledger = CandidateLedger();
                    foreach (var receipt in batch) ApplyReceipt(ledger, receipt);
                    PublishLedger(context, ledger, () =>
                    {
                        foreach (var receipt in batch)
                        {
                            if (receipts.Count == 0 || !ReferenceEquals(receipts.Peek(), receipt)) throw new InvalidOperationException("收藏已提交队列前缀变化。");
                            receipts.Dequeue();
                        }
                    });
                });
                if (publication != null || outcome != CollectionBusinessOutcome.Committed) return;
            }
            AdvanceSources();
        }
        finally { draining = false; }
    }
    private static void ApplyReceipt(CollectionLedger.Document ledger, Receipt receipt)
    {
        var seed = receipt.Context.Run + ":" + receipt.Context.Slot;
        if (receipt.Kind == ReceiptKind.Box) CollectionProgress.AcquireBox(ledger, receipt.Id, receipt.Tier, receipt.Day, seed);
        else if (receipt.Kind == ReceiptKind.Scavenge)
        {
            if (ledger.Progress.ScavengeReceipts.Add(receipt.Source)) CollectionProgress.Scavenge(ledger, receipt.Day, seed);
        }
        else
        {
            if (receipt.Computer) ledger.Progress.SoldComputers.Add(receipt.Id);
            if (receipt.Source.Length == 0 || ledger.Progress.FoodVisits.ContainsKey(receipt.Source)) return;
            var eligible = CollectionEarningRules.FoodEligible(receipt.Day, ledger.Progress.FoodVisits.Count, ledger.Progress.FoodVisits.Values.Distinct().Count());
            ledger.Progress.FoodVisits.Add(receipt.Source, receipt.Day);
            if (eligible && !CollectionProgress.Has(ledger, "fish_ornament"))
                ledger.Entries = CollectionLedger.Reserve(ledger, CollectionProgress.Type("fish_ornament"), "food:" + receipt.Source, "intact").Entries;
        }
    }
    internal bool RecordNight(int day, ServerRoomEconomy.DayResult result, IReadOnlyList<ServerRoomEconomy.MachineFact> facts)
    {
        if (!BeforeSave()) return false;
        return Run(() =>
        {
            var context = adapter.ReadContext(); if (context == null) return;
            var produced = result.Plan.Machines.Where(machine => machine.Runs && machine.Production.ProducedCoin > 0).ToArray();
            if (produced.Length == 0) { outcome = CollectionBusinessOutcome.Committed; return; }
            var ledger = CandidateLedger(); var progress = ledger.Progress; var changed = progress.MiningDays.Add(day);
            foreach (var machine in produced) changed |= progress.Coins.Add(machine.Coin);
            if (produced.Select(machine => machine.UniqueId).Distinct().Count() >= 3 &&
                produced.Any(machine => facts.Any(fact => fact.UniqueId == machine.UniqueId && fact.Kind == "mining" && fact.Tier == 5)))
                changed |= progress.DoctorDays.Add(day);
            if (changed) PublishLedger(context, ledger);
            else outcome = CollectionBusinessOutcome.Committed;
        }) == CollectionBusinessOutcome.Committed;
    }
}
