using System;
using System.Linq;
using PCExpansion.Logic.Collection;

namespace PCExpansion;

internal sealed partial class CollectionBusinessRuntime
{
    internal sealed class ShopToken
    {
        private readonly CollectionBusinessRuntime owner;
        internal readonly CollectionBusinessContext Context;
        internal readonly StoreClient Client;
        internal readonly string Slug;
        internal readonly long Generation;
        internal bool Used;
        internal ShopToken(CollectionBusinessRuntime owner, CollectionBusinessContext context, StoreClient client, string slug, long generation)
        { this.owner = owner; Context = context; Client = client; Slug = slug; Generation = generation; }
        internal bool BelongsTo(CollectionBusinessRuntime value) => ReferenceEquals(owner, value);
    }
    internal sealed class ShopView
    {
        internal string Slug { get; }
        internal int Price { get; }
        internal bool CanPurchase => Token != null;
        internal string Reason { get; }
        internal ShopToken? Token { get; }
        internal ShopView(string slug, string reason, ShopToken? token)
        { Slug = slug; Price = CollectionShopRules.Price(slug); Reason = reason; Token = token; }
    }
    private enum PaymentKind { ShopDebit, QuestCredit }
    private sealed class Payment
    {
        internal readonly CollectionBusinessContext Context;
        internal readonly PaymentKind Kind;
        internal readonly string Name, Receipt;
        internal readonly int Before, Amount;
        internal bool Ready, Paid;
        internal Payment(CollectionBusinessContext context, PaymentKind kind, string name, string receipt, int before, int amount)
        { Context = context; Kind = kind; Name = name; Receipt = receipt; Before = before; Amount = amount; }
    }
    private sealed class Opening
    {
        internal readonly CollectionBusinessContext Context;
        internal readonly int Day;
        internal bool Failed, InProgress;
        internal Opening(CollectionBusinessContext context, int day) { Context = context; Day = day; }
    }
    private Payment? payment;
    private Opening? opening;
    private long shopGeneration;
    private UiReference restoredClient, departingClient;
    private CollectionBusinessContext? restoredContext, departingContext;
    private const string VisitTag = "PCREPAIR_COLLECTION_MERCHANT_VISIT_";

    internal ShopView OpenShop(string slug)
    {
        CloseShop();
        if (!BeforeSave()) return new ShopView(slug, "unresolved", null);
        ShopView view = new(slug, "unavailable", null);
        Run(() =>
        {
            var context = adapter.ReadContext(); if (context == null || !adapter.ShopAvailable) return;
            var client = adapter.Client(context);
            if (client == null || !adapter.ClientCurrent(context, client)) return;
            var state = Current;
            if (state.Shops.Purchases.Any(purchase => purchase.Slug == slug) ||
                !CollectionShopRules.CanOffer(slug, CollectionProgress.Has(state.Ledger, slug), state.Shops.DoctorUnlocked, adapter.HatMissed)) return;
            view = new ShopView(slug, "", new ShopToken(this, context, client, slug, shopGeneration));
        });
        if (view.Token != null) Present(() => shop.Show(view));
        return view;
    }
    internal CollectionBusinessOutcome Purchase(ShopToken token)
    {
        if (!adapter.Enabled || !token.BelongsTo(this) || token.Used || token.Generation != shopGeneration || Pending) return CollectionBusinessOutcome.Refused;
        string? purchasedReceipt = null;
        var result = Run(() =>
        {
            if (!adapter.IsCurrent(token.Context) || !adapter.ClientCurrent(token.Context, token.Client) || !adapter.ShopAvailable)
            { outcome = CollectionBusinessOutcome.Stale; return; }
            var ledger = CandidateLedger();
            var value = ledger.Progress.Data.TryGetValue(CollectionShopsState.Key, out var raw) ? CollectionShopsState.Read(raw) : new();
            if (value.Purchases.Any(purchase => purchase.Slug == token.Slug) ||
                !CollectionShopRules.CanOffer(token.Slug, CollectionProgress.Has(ledger, token.Slug), value.DoctorUnlocked, adapter.HatMissed))
            { outcome = CollectionBusinessOutcome.Stale; return; }
            var cash = adapter.Cash(token.Context); var price = CollectionShopRules.Price(token.Slug);
            if (!CollectionShopRules.CanAfford(token.Slug, cash))
            { Present(() => adapter.Notify(ShopText("insufficient"))); return; }
            var receipt = Guid.NewGuid().ToString("N"); purchasedReceipt = receipt;
            var original = new Payment(token.Context, PaymentKind.ShopDebit, token.Slug, receipt, cash, -price);
            token.Used = true;
            value.Purchases.Add(new CollectionShopsState.Purchase { Slug = token.Slug, Receipt = receipt, Before = cash, Target = cash - price });
            ledger.Progress.Data[CollectionShopsState.Key] = CollectionShopsState.Write(value);
            PublishLedger(token.Context, ledger, () => original.Ready = true, startingPayment: original);
        });
        if (publication == null && payment != null) result = Run(ExecutePayment);
        if (result == CollectionBusinessOutcome.Committed) { Present(CloseShop); AdvanceSources(purchasedReceipt); }
        return result;
    }
    private void ExecutePayment()
    {
        var original = payment; if (original == null) return;
        adapter.RequireCurrent(original.Context);
        if (!original.Ready && original.Kind == PaymentKind.QuestCredit && !original.Paid)
        {
            PrepareQuestPayment();
            if (publication != null) return;
        }
        if (!original.Ready) { outcome = CollectionBusinessOutcome.Unknown; return; }
        if (!original.Paid)
        {
            if (adapter.Cash(original.Context) != original.Before) { outcome = CollectionBusinessOutcome.Unknown; return; }
            // Mark the in-memory command before crossing the native boundary.
            // A throwing cash operation is never retried or refunded.
            original.Paid = true;
            adapter.ChangeCash(original.Context, original.Amount);
        }
        var ledger = CandidateLedger();
        if (original.Kind == PaymentKind.ShopDebit)
        {
            var value = CollectionShopsState.Read(ledger.Progress.Data[CollectionShopsState.Key]);
            var purchase = value.Purchases.Single(item => item.Receipt == original.Receipt && item.Slug == original.Name);
            if (purchase.Phase != "prepared") throw new InvalidOperationException("收藏付款阶段变化。");
            // Terminal by default: if this publication becomes Unknown, no
            // later world event can reinterpret it as an unattempted delivery.
            // The successful live Purchase alone may start its first reward.
            purchase.Phase = "complete";
            ledger.Progress.Data[CollectionShopsState.Key] = CollectionShopsState.Write(value);
        }
        else
        {
            var node = CollectionQuestsState.Read(ledger.Progress.Data, "xiya");
            if (node.Phase != "payment" || node.Receipt != original.Receipt || !node.PaymentAttempted ||
                adapter.State.Items.Any(record => record.Id == node.Goods)) throw new InvalidOperationException("服务器货款凭据变化。");
            node.Phase = "reward"; node.Completed = 1; node.Delivery = null;
            CollectionQuestsState.Write(ledger.Progress.Data, "xiya", node);
        }
        PublishLedger(original.Context, ledger, () => { if (ReferenceEquals(payment, original)) payment = null; });
    }
    private void AdvanceSources(string? purchasedReceipt = null)
    {
        if (!adapter.Enabled || advancingSources || executing || publication != null || payment != null || ReceiptPending || !OwnerCurrent() || !adapter.State.Ready) return;
        advancingSources = true;
        try
        {
            // Each Request runs after our source lease is released. A pending
            // physical reward owns its own barrier and can wait durably.
            foreach (var purchase in Current.Shops.Purchases.Where(item => item.Phase == "paid" ||
                item.Phase == "complete" && item.Receipt == purchasedReceipt).ToArray())
            {
                var reward = adapter.Rewards.Request(purchase.Slug, "shop:" + purchase.Receipt, purchase.Slug == "doctor_machine");
                // Only ordinary capacity/channel waiting keeps an earned source
                // eligible. A failed/unknown attempt finishes without compensation.
                var nextPhase = reward == RewardOutcome.Waiting ||
                    reward == RewardOutcome.Refused && !adapter.Rewards.SourceFinished(purchase.Slug) ? "paid" : "complete";
                if (nextPhase == purchase.Phase) continue;
                Run(() =>
                {
                    var context = adapter.ReadContext(); if (context == null) return;
                    var ledger = CandidateLedger(); var value = CollectionShopsState.Read(ledger.Progress.Data[CollectionShopsState.Key]);
                    var current = value.Purchases.Single(item => item.Receipt == purchase.Receipt && item.Slug == purchase.Slug);
                    if (current.Phase != purchase.Phase) return;
                    current.Phase = nextPhase; ledger.Progress.Data[CollectionShopsState.Key] = CollectionShopsState.Write(value);
                    PublishLedger(context, ledger);
                });
                if (Pending) return;
            }
            adapter.Rewards.AdvanceEarned();
        }
        finally { advancingSources = false; }
    }
    private void AdvanceQuestReward(string name)
    {
        if (executing || publication != null || payment != null || ReceiptPending || !OwnerCurrent() || !adapter.State.Ready) return;
        var node = Current.Quests[name]; if (node.Phase != "reward") return;
        if (!CollectionReward.CanFinishSource(adapter.Rewards.Request(CollectionQuestRules.Slug(name), "quest:" + name + ":" + node.Receipt))) return;
        Run(() =>
        {
            var context = adapter.ReadContext(); if (context == null) return;
            var ledger = CandidateLedger(); var current = CollectionQuestsState.Read(ledger.Progress.Data, name);
            if (current.Phase != "reward" || current.Receipt != node.Receipt) return;
            current.Phase = "done"; CollectionQuestsState.Write(ledger.Progress.Data, name, current);
            PublishLedger(context, ledger);
        });
    }
    internal void OnOpenDay(PlayerStore store)
    {
        if (executing || !OwnerCurrent()) return;
        var context = adapter.ReadContext();
        if (context == null || !ReferenceEquals(context.Owner, store)) return;
        opening = new Opening(context, adapter.Day);
        AdvanceMerchant();
    }
    internal void OnDoctorStock()
    {
        if (!OwnerCurrent() || !adapter.State.Ready || !BeforeSave()) return;
        if (!Current.Shops.DoctorUnlocked && CollectionShopRules.DoctorUnlocked(adapter.Day, Current.Ledger.Progress.DoctorDays.Count))
            Run(() =>
            {
                var context = adapter.ReadContext(); if (context == null) return;
                var ledger = CandidateLedger(); var value = ledger.Progress.Data.TryGetValue(CollectionShopsState.Key, out var raw) ? CollectionShopsState.Read(raw) : new();
                value.DoctorUnlocked = true; ledger.Progress.Data[CollectionShopsState.Key] = CollectionShopsState.Write(value);
                PublishLedger(context, ledger);
            });
        if (!Pending && Current.Shops.DoctorUnlocked) OpenShop("doctor_machine");
    }
    private void AdvanceMerchant()
    {
        var intent = opening;
        if (!adapter.Enabled || intent == null || intent.Failed || intent.InProgress || Pending || !adapter.IsCurrent(intent.Context)) return;
        var firstGift = CollectionShopRules.FishIntroductionDue(intent.Day, CollectionProgress.Has(Current.Ledger, "fish_ornament"));
        var regularVisit = CollectionShopRules.VisitDue(intent.Day) &&
            adapter.HatMissed && !CollectionProgress.Has(Current.Ledger, "jiang_bai_hat");
        if (!firstGift && !regularVisit)
        { opening = null; return; }
        if (!adapter.StoryReady || intent.Context.Owner.storeClientManager?.clientStack == null) return;
        var value = Current.Shops;
        if (value.VisitDay != intent.Day)
        {
            Run(() =>
            {
                var ledger = CandidateLedger(); var next = ledger.Progress.Data.TryGetValue(CollectionShopsState.Key, out var raw) ? CollectionShopsState.Read(raw) : new();
                next.VisitDay = intent.Day; next.Visit = Guid.NewGuid().ToString("N"); next.Queued = false;
                if (firstGift) ledger.Progress.Data[FishGiftKey] = "45";
                ledger.Progress.Data[CollectionShopsState.Key] = CollectionShopsState.Write(next);
                PublishLedger(intent.Context, ledger);
            });
            if (Pending) return;
            value = Current.Shops;
        }
        var manager = intent.Context.Owner.storeClientManager;
        bool Match(StoreClient? client) => CollectionShops.IsMerchant(client) && client!.IsTag(VisitTag + value.Visit);
        bool Exists() => Match(intent.Context.Owner.currentClientInstance?.GetClientBlueprint()) || manager.clientStack.Any(Match);
        intent.InProgress = true;
        try
        {
            var result = Run(() =>
            {
                var exists = Exists();
                if (!exists && !value.Queued)
                {
                    var visitor = CollectionShops.CreateMerchant(); visitor.AddTag(VisitTag + value.Visit);
                    manager.AddClient(visitor);
                    exists = true;
                }
                adapter.RequireCurrent(intent.Context);
                if (exists && !value.Queued)
                {
                    var ledger = CandidateLedger(); var next = CollectionShopsState.Read(ledger.Progress.Data[CollectionShopsState.Key]);
                    if (next.Visit != value.Visit) throw new InvalidOperationException("收藏商人访问凭据变化。");
                    next.Queued = true; ledger.Progress.Data[CollectionShopsState.Key] = CollectionShopsState.Write(next);
                    PublishLedger(intent.Context, ledger, () => opening = null);
                }
                else if (value.Queued) opening = null;
            });
            if (result is CollectionBusinessOutcome.Failed or CollectionBusinessOutcome.Unknown) intent.Failed = true;
        }
        finally { intent.InProgress = false; }
    }
    internal void ClientStarted(PlayerStore store)
    {
        CloseShop();
        var context = adapter.ReadContext(); if (context == null || !ReferenceEquals(store, context.Owner)) return;
        var client = adapter.Client(context);
        if (client == null || !CollectionShops.IsMerchant(client) || !adapter.ClientCurrent(context, client)) return;
        if (departingContext != null && adapter.IsCurrent(departingContext) && departingClient == client.ReferenceKey()) return;
        if (FishGiftPending) return;
        if (client.IsTag(VisitTag + Current.Shops.Visit) && adapter.HatMissed) OpenShop("jiang_bai_hat");
    }
    internal void ClientEnded()
    {
        var context = adapter.ReadContext();
        departingContext = context; departingClient = context == null ? UiReference.Zero : adapter.Client(context)?.ReferenceKey() ?? UiReference.Zero;
        restoredClient = UiReference.Zero; CloseShop(); dialogue.Close(); questGeneration++;
    }
    private void RestoreMerchant()
    {
        AdvanceMerchant();
        var context = adapter.ReadContext(); if (context == null) return;
        var client = adapter.Client(context); if (client == null || !CollectionShops.IsMerchant(client) || !adapter.ClientCurrent(context, client)) return;
        if (restoredContext != null && adapter.IsCurrent(restoredContext) && restoredClient == client.ReferenceKey()) return;
        ClientStarted(context.Owner); restoredContext = context; restoredClient = client.ReferenceKey();
    }
    internal static string ShopText(string key) => LanguageText.Get("collection.shops." + key);
}
