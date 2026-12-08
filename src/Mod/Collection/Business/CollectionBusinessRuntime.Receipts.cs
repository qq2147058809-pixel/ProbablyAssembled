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
        internal readonly bool DirectPurchase;
        internal readonly TradeScope? Parent;
        internal (string Visit, string Slug)? AyeOffer;
        internal AyeWholesaleCall? Wholesale;
        internal bool DoctorOriginal;
        internal long ChildrenDelta;
        internal int Amount, Id, Tier;
        internal UiReference Item;
        internal GameItem? Bought;
        internal bool Callback, Conflict, Computer, NpcConflict, ObservationFailed;
        internal readonly NpcStoriesRuntime? Stories;
        internal readonly string StoryReceipt = "native-trade:" + Guid.NewGuid().ToString("N");
        internal TradeScope(CollectionBusinessRuntime runtime, CollectionBusinessContext context, StoreClient? client,
            int cash, int day, MethodBase method, TradeScope? parent)
        {
            Runtime = runtime; Context = context; Client = client; Cash = cash; Day = day; Parent = parent;
            Buy = method.Name != nameof(PlayerStore.SellItem);
            DirectPurchase = method.Name == nameof(PlayerStore.BuyItem);
            Stories = WorkroomDriver.Current?.NpcStories;
        }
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
    private enum ReceiptKind { Box, Sale, Scavenge, AyePurchase, AyeWholesale, DoctorPurchase }
    private sealed class Receipt
    {
        internal readonly CollectionBusinessContext Context;
        internal readonly ReceiptKind Kind;
        internal readonly int Id, Tier, Day;
        internal readonly string Source;
        internal readonly bool Computer;
        internal readonly CollectionShopsState.Purchase? AyePurchase;
        internal readonly CollectionShopsState.WholesalePurchase? AyeWholesale;
        internal Receipt(CollectionBusinessContext context, ReceiptKind kind, int id, int tier, int day, string source, bool computer = false)
        { Context = context; Kind = kind; Id = id; Tier = tier; Day = day; Source = source; Computer = computer; }

        internal Receipt(CollectionBusinessContext context, CollectionShopsState.Purchase purchase)
            : this(context, ReceiptKind.AyePurchase, 0, 0, 0, "")
        { AyePurchase = purchase; }

        internal Receipt(CollectionBusinessContext context, CollectionShopsState.WholesalePurchase purchase)
            : this(context, ReceiptKind.AyeWholesale, 0, 0, 0, "")
        { AyeWholesale = purchase; }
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
    // Diagnostic only: a failed native observation is dropped, never replayed.
    // It owns no payment, publication or native candidate. Those owners retain
    // their independent save barriers; this fact must not lock the entire save.
    private ReceiptFault? unresolvedReceipt;
    private bool draining;
    private bool NativeAdmission(Action enter)
    {
        if (!adapter.Enabled || !OwnerCurrent() || executing) return false;
        if (!BeforeSave() || Pending || adapter.Rewards.Pending) return false;
        // Install the scope while the actual storage lease still excludes other
        // commands. Its retained scope protects the later native method body.
        return Run(enter) == CollectionBusinessOutcome.Committed && !lastRunFaulted;
    }
    internal bool BeginTrade(PlayerStore store, MethodBase method, out TradeScope? scope)
    {
        scope = null;
        if (!adapter.Enabled) return false;
        if (trade != null)
        {
            // A real nested native trade belongs to the existing parent scope,
            // whose pending barrier would reject an ordinary new admission.
            if (executing || publication != null || payment != null || scavenging != null ||
                !adapter.IsCurrent(trade.Context)) return false;
            scope = CaptureTrade(store, method);
            if (scope == null) return false;
            trade = scope; return true;
        }
        // Each native BuyItem in Aye's cart can finish before its receipt can
        // acquire the writer. The next original still needs its own cash and
        // trade scope while the preceding confirmed receipt waits to publish.
        if (method.Name == nameof(PlayerStore.BuyItem) && suppliedAye is { } supplied &&
            BeforeSave() && opening?.InProgress != true && !adapter.Rewards.Pending &&
            adapter.IsCurrent(supplied.Context))
        {
            var purchase = CaptureTrade(store, method);
            if (purchase?.Client is { } seller && seller.ReferenceKey() == supplied.Client &&
                TryGetAyeTradeVisit(purchase.Context, seller, out var visit) && visit == supplied.Visit)
            {
                trade = scope = purchase;
                return true;
            }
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
        var cash = adapter.Cash(context);
        var day = adapter.Day;
        if (!adapter.IsCurrent(context)) return null;
        return new TradeScope(this, context, client, cash, day, method, trade);
    }
    internal void EndTrade(TradeScope scope, Exception? error)
    {
        if (ReferenceEquals(trade, scope) && !adapter.IsCurrent(scope.Context))
        {
            trade = scope.Parent;
            if (trade == null && bound != null && adapter.IsCurrent(bound)) ActivateBoundSession();
            return;
        }
        long? ownDelta=null;
        try
        {
            if (!ReferenceEquals(trade, scope)) throw new InvalidOperationException("收藏成交嵌套作用域变化。");
            var delta = (long)adapter.Cash(scope.Context) - scope.Cash;
            if (scope.Parent != null) scope.Parent.ChildrenDelta += delta;
            ownDelta=delta-scope.ChildrenDelta;
            var paid = scope.Buy ? -ownDelta.Value : ownDelta.Value;
            if (scope.Wholesale is { } wholesale)
            {
                if (!scope.ObservationFailed) ConfirmAyeWholesale(scope, wholesale, paid, error);
                return;
            }

            if (!scope.ObservationFailed && scope.AyeOffer is { } offer)
                ConfirmAyePurchase(scope, offer, paid, error);
            if (!scope.ObservationFailed && scope.DoctorOriginal && !scope.Conflict && paid == scope.Amount &&
                scope.Bought is { } original && IsAcquiredOriginal(original, scope.Item, scope.Id, 1))
                Enqueue(new Receipt(scope.Context, ReceiptKind.DoctorPurchase, scope.Id, 0, scope.Day, Guid.NewGuid().ToString("N")));
            // A native exception may arrive between the cash and ownership steps.
            // Earlier completed child trades still contribute to the parent's cash accounting.
            if (scope.ObservationFailed || error != null && (!scope.Callback || scope.Conflict || scope.Amount <= 0 ||
                paid != scope.Amount || scope.Bought == null || scope.Bought.uniqueId != scope.Id ||
                GeneralHelper.IsItemOwned(scope.Bought) != scope.Buy))
            {
                ownDelta = null;
                return;
            }
            var tracked = scope.Computer || scope.Tier >= 4;
            if (tracked && scope.Callback && !scope.Conflict && scope.Amount > 0 && paid == scope.Amount)
            {
                if (!scope.Buy)
                {
                    if (scope.Bought == null || GeneralHelper.IsItemOwned(scope.Bought))
                        throw new InvalidOperationException("收款后出售实物仍归玩家。");
                    Enqueue(new Receipt(scope.Context, ReceiptKind.Sale, scope.Id, 0, scope.Day, "", scope.Computer));
                }
                else if (scope.Bought is { } item && IsBox(item) && item.parentInventory != null &&
                    WorkroomStorage.Contains(item.parentInventory, item) && GeneralHelper.IsItemOwned(item))
                    Enqueue(new Receipt(scope.Context, ReceiptKind.Box, scope.Id, scope.Tier, scope.Day, ""));
            }
            else if (tracked && paid != 0) throw new InvalidOperationException("收藏成交回调与即时现金变化不一致。");
        }
        catch (Exception failure)
        {
            if (error != null) ownDelta = null;
            unresolvedReceipt = new ReceiptFault(scope.Context, scope, failure);
            adapter.Report("dropped-progress/trade-readback", failure);
        }
        finally
        {
            if (ReferenceEquals(trade, scope))
            {
                trade = scope.Parent;
                try { Drain(); }
                catch (Exception failure) { NativeFailure("trade-drain", scope, failure); }
            }
        }
        // NPC publication failures belong to the original story owner. They must
        // never enter the collection receipt catch or widen its tracked predicate.
        if (!ownDelta.HasValue || scope.Stories == null) return;
        try
        {
            scope.Stories.ObserveTrade(scope.Context.Owner,scope.Client,scope.Buy,scope.Amount,
                scope.Callback,scope.Conflict || scope.NpcConflict,ownDelta.Value,scope.StoryReceipt);
        }
        catch (Exception failure) { adapter.Report("dropped-progress/story-trade-readback", failure); }
    }
    internal void BoughtCallback(PlayerStore store, GameItem item, int amount)
    {
        var scope = trade;
        if (scope == null || !scope.Buy || !ReferenceEquals(scope.Context.Owner, store) || item == null) return;
        try
        {
            if (scope.Wholesale is { } wholesale)
            {
                ObserveWholesaleBought(scope, wholesale, item);
                return;
            }
            var firstCallback = !scope.Callback;
            TradeCallback(scope, item, amount); scope.Bought = item; scope.Tier = IsBox(item) ? CaseUnboxing.TierOf(item) : 0;
            if (firstCallback && scope.Client is { } doctor && IsDoctor(doctor) &&
                IsUnownedDoctorStock(item))
                scope.DoctorOriginal = true;
            if (firstCallback && scope.DirectPurchase && scope.Client is { } client &&
                TryGetAyeTradeVisit(scope.Context, client, out var visit))
            {
                if (AyeShopStock.TryReadOffer(item, visit, out var slug) && !GeneralHelper.IsItemOwned(item) &&
                    WorkroomStorage.Contains(item.parentInventory, item))
                    scope.AyeOffer = (visit, slug);
            }
            else
                scope.NpcConflict |= adapter.Client(scope.Context)?.ReferenceKey() != scope.Client?.ReferenceKey();
        }
        catch (Exception failure) { TradeObservationFailed(scope, "buy-callback", failure); }
    }
    private void ConfirmAyePurchase(TradeScope scope, (string Visit, string Slug) offer, long paid, Exception? error)
    {
        if (error != null && paid == 0) return;
        // REV16 assigns ownership in OnItemBought before debiting cash. The
        // finalizer must see both. A full inventory or the player's setting
        // can leave the acquired original in the negotiation inventory.
        if (scope.Conflict || scope.NpcConflict || scope.Amount < 0 || scope.Amount > scope.Cash || paid != scope.Amount ||
            scope.Bought is not { } item || !IsAcquiredOriginal(item, scope.Item, scope.Id, 1))
            throw new InvalidOperationException("阿夜原生成交的实扣或原物归属未确认。");

        Enqueue(new Receipt(scope.Context, new CollectionShopsState.Purchase
        {
            Slug = offer.Slug,
            Visit = offer.Visit,
            Receipt = Guid.NewGuid().ToString("N"),
            Phase = "native",
            NativeId = scope.Id,
            Before = scope.Cash,
            Target = scope.Cash - scope.Amount
        }));
    }
    private static bool IsAcquiredOriginal(GameItem item, UiReference reference, int nativeId, int count) =>
        item.ReferenceKey() == reference && item.uniqueId == nativeId && item.unitCount == count &&
        WorkroomStorage.Contains(item.parentInventory, item) && GeneralHelper.IsItemOwned(item);

    internal void SoldCallback(StoreClient client, GameItem item, int amount)
    {
        var scope = trade;
        if (scope == null || scope.Buy || item == null) return;
        try
        {
            if (scope.Client?.ReferenceKey() != client.ReferenceKey()) return;
            TradeCallback(scope, item, amount); scope.Bought = item;
            var machine = WorkroomMachineAssembly.Read(item);
            scope.Computer = machine?.Kind == WorkroomMachineAssembly.Case && WorkroomMachineAssembly.Assess(machine).AllowsTierRange(4, 5);
        }
        catch (Exception failure) { TradeObservationFailed(scope, "sell-callback", failure); }
    }
    private void TradeObservationFailed(TradeScope scope, string phase, Exception failure)
    {
        if (scope.ObservationFailed) return;
        scope.ObservationFailed = true;
        unresolvedReceipt = new ReceiptFault(scope.Context, scope, failure);
        adapter.Report("dropped-progress/" + phase, failure);
    }
    private static void TradeCallback(TradeScope scope, GameItem item, int amount)
    {
        if (scope.Callback && (scope.Item != item.ReferenceKey() || scope.Amount != amount)) scope.Conflict = true;
        scope.Callback = true; scope.Item = item.ReferenceKey(); scope.Id = item.uniqueId; scope.Amount = amount;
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
        { unresolvedReceipt = new ReceiptFault(scope.Context, scope, failure); adapter.Report("dropped-progress/scavenge-readback", failure); }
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
            adapter.Report("dropped-progress/native-accept", failure);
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
    internal void StorageBatchReleased(long epoch)
    {
        if (!adapter.Enabled) return;
        var pending = receipts.FirstOrDefault(receipt => receipt.Context.Epoch == epoch &&
            receipt.Kind is ReceiptKind.AyePurchase or ReceiptKind.AyeWholesale);
        if (pending == null) return;

        try { DrainReceipts(advanceSources: false); }
        catch (Exception failure) { NativeFailure("storage-batch-receipts", pending, failure); }
    }
    internal void Drain() => DrainReceipts(advanceSources: true);

    private void DrainReceipts(bool advanceSources)
    {
        if (draining || executing || publication != null || payment != null || trade != null || scavenging != null ||
            !OwnerCurrent()) return;
        draining = true;
        try
        {
            while (receipts.Count != 0)
            {
                var batch = receipts.ToArray(); var context = batch[0].Context;
                RunOriginal(() =>
                {
                    foreach (var receipt in batch) adapter.RequireCurrent(receipt.Context);
                    var ledger = CandidateLedger();
                    foreach (var receipt in batch) ledger = ApplyReceipt(ledger, receipt);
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
            if (advanceSources) AdvanceSources();
        }
        finally { draining = false; }
    }
    private static CollectionLedger.Document ApplyReceipt(CollectionLedger.Document ledger, Receipt receipt)
    {
        if (receipt.Kind == ReceiptKind.AyePurchase) return ApplyAyePurchase(ledger, receipt.AyePurchase!);
        if (receipt.Kind == ReceiptKind.AyeWholesale) return ApplyAyeWholesale(ledger, receipt.AyeWholesale!);
        if (receipt.Kind == ReceiptKind.DoctorPurchase)
            return DoctorAlreadyBought(ReadShops(ledger), ledger) ? ledger :
                RegisterShopCollection(ledger, CollectionShopRules.DoctorOriginal, "broken", receipt.Source, receipt.Id);

        var seed = receipt.Context.Run + ":" + receipt.Context.Slot;
        if (receipt.Kind == ReceiptKind.Box) CollectionProgress.AcquireBox(ledger, receipt.Id, receipt.Tier, receipt.Day, seed);
        else if (receipt.Kind == ReceiptKind.Scavenge)
        {
            if (ledger.Progress.ScavengeReceipts.Add(receipt.Source)) CollectionProgress.Scavenge(ledger, receipt.Day, seed);
        }
        else
        {
            if (receipt.Computer) ledger.Progress.SoldComputers.Add(receipt.Id);
        }
        return ledger;
    }

    private static CollectionLedger.Document ApplyAyePurchase(CollectionLedger.Document ledger, CollectionShopsState.Purchase purchase)
    {
        var shops = CollectionShopsState.Read(ledger.Progress.Data[CollectionShopsState.Key]);
        if (shops.Visit != purchase.Visit || !AyeOfferAvailable(shops, ledger, purchase.Slug))
            throw new InvalidOperationException("阿夜成交凭据不匹配原访问货单。");

        if (GalleryCatalog.Find(purchase.Slug) is { Index: < 3 })
        {
            GalleryCustody.MarkPurchased(ledger, purchase.Slug);
            return ledger;
        }
        if (purchase.Slug == CollectionShopRules.Hat)
            ledger = RegisterShopCollection(ledger, CollectionShopRules.Hat, "intact", purchase.Receipt, purchase.NativeId!.Value);

        shops.Purchases.Add(purchase);
        ledger.Progress.Data[CollectionShopsState.Key] = CollectionShopsState.Write(shops);
        return ledger;
    }

    private static CollectionLedger.Document RegisterShopCollection(CollectionLedger.Document ledger, string slug, string condition,
        string receipt, int nativeId)
    {
        var type = CollectionProgress.Type(slug);
        var source = "shop:" + receipt;
        ledger = CollectionLedger.Reserve(ledger, type, source, condition);
        ledger = CollectionLedger.AttachPending(ledger, type, source, nativeId, receipt);
        ledger = CollectionLedger.Acquire(ledger, type, source, nativeId, receipt);
        var entry = ledger.Entries.Single(value => value.TypeId == type);
        return CollectionLedger.TransferExternal(ledger, type, entry.InstanceId);
    }

    internal bool RecordNight(int day, ServerRoomEconomy.DayResult result, IReadOnlyList<ServerRoomEconomy.MachineFact> facts,
        ServerRoomRuntime.NightTicket? original = null)
    {
        var context = original == null ? adapter.ReadContext() : adapter.OriginalNightContext(original, day, result, facts);
        if (context == null || !BeforeSave()) return false;
        var previous = RecoveringOriginal;
        if (original != null) RecoveringOriginal = true;
        try
        {
            return Run(() =>
            {
                if (original != null && adapter.OriginalNightContext(original, day, result, facts) == null) return;
                adapter.RequireCurrent(context);
                var produced = result.Plan.Machines.Where(machine => machine.Runs && machine.Production.ProducedCoin > 0).ToArray();
                if (produced.Length == 0) { outcome = CollectionBusinessOutcome.Committed; return; }
                var ledger = CandidateLedger(); var progress = ledger.Progress; var changed = progress.MiningDays.Add(day);
                foreach (var machine in produced) changed |= progress.Coins.Add(machine.Coin);
                if (changed) PublishLedger(context, ledger);
                else outcome = CollectionBusinessOutcome.Committed;
            }) == CollectionBusinessOutcome.Committed;
        }
        finally { RecoveringOriginal = previous; }
    }
}
