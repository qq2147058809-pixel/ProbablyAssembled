using System;
using System.Linq;
using PCExpansion.Logic.Collection;
using Stock = PCExpansion.CollectionShopsState.Stock;
using VisitKind = PCExpansion.CollectionShopsState.VisitKind;

namespace PCExpansion;

internal sealed partial class CollectionBusinessRuntime
{
    internal sealed class MerchantDismissal
    {
        internal readonly CollectionBusinessRuntime Runtime;
        internal readonly CollectionBusinessContext Context;
        internal readonly StoreClientInstance Instance;
        internal readonly StoreClient? Client;
        internal readonly string Visit;
        internal int PublicationAttempts;

        internal MerchantDismissal(CollectionBusinessRuntime runtime, CollectionBusinessContext context,
            StoreClientInstance instance, StoreClient? client, string visit)
        { Runtime = runtime; Context = context; Instance = instance; Client = client; Visit = visit; }
    }

    private sealed class Payment
    {
        internal readonly CollectionBusinessContext Context;
        internal readonly string Receipt;
        internal readonly int Before, Amount;
        internal bool Ready, Paid;
        internal Payment(CollectionBusinessContext context, string receipt, int before, int amount)
        { Context = context; Receipt = receipt; Before = before; Amount = amount; }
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
    private UiReference departingClient;
    private CollectionBusinessContext? departingContext;
    private (CollectionBusinessContext Context, int Day, bool Migrated, bool RetryAtOpening)? ownership;
    private (CollectionBusinessContext Context, string Visit, Stock Offers)? arrival;
    private MerchantDismissal? departure;
    private (CollectionBusinessContext Context, UiReference Client, string Visit, bool GalleryEnabled, bool Complete)? suppliedAye;
    private bool ayeSpaceFreed;
    private static readonly string[] AyeGoods = { CollectionShopRules.Hat, CollectionShopRules.ProductionMachine, CollectionShopRules.Coprocessor };
    internal const string VisitTag = "PCREPAIR_COLLECTION_MERCHANT_VISIT_";

    private const string DoctorStockTag = "PCREPAIR_DOCTOR_ORIGINAL_STOCK";

    private static bool DoctorAlreadyBought(CollectionShopsState.Document shops, CollectionLedger.Document ledger) =>
        shops.Purchases.Any(purchase => purchase.Slug == CollectionShopRules.DoctorOriginal) ||
        CollectionProgress.Has(ledger, CollectionShopRules.DoctorOriginal);

    internal static bool IsUnownedDoctorStock(GameItem item) =>
        item.identifier == CollectionHardwareProfiles.DoctorBrokenIdentifier && item.IsTag(DoctorStockTag) && !GeneralHelper.IsItemOwned(item);

    private static bool MatchesVisit(StoreClient? client, CollectionShopsState.Document value) =>
        value.Visit.Length != 0 && CollectionShops.IsMerchant(client) && client!.IsTag(VisitTag + value.Visit);

    private bool IsAyeSale(StoreClient client, CollectionShopsState.Document value) =>
        value.Kind == VisitKind.Sale && value.VisitDay == adapter.Day && !value.Departed &&
        value.Offers != Stock.None && MatchesVisit(client, value);

    internal bool TryGetAyeTradeVisit(CollectionBusinessContext context, StoreClient client, out string visit)
    {
        visit = "";
        if (!CollectionShops.IsMerchant(client) || !adapter.ClientCurrent(context, client)) return false;
        var value = Current.Shops;
        if (!value.SellingStarted || !IsAyeSale(client, value) || GiftBlocksTrade(value)) return false;
        visit = value.Visit;
        return true;
    }

    private static bool AyeOfferAvailable(CollectionShopsState.Document value, CollectionLedger.Document ledger, string slug)
    {
        if (GalleryCatalog.Find(slug) is { Index: < 3 })
            return value.Kind == VisitKind.Sale && !GalleryCustody.WasPurchased(ledger, slug);
        var obtained = value.Purchases.Any(purchase => purchase.Slug == slug) ||
            value.WholesalePurchases.Any(order => (order.Visit == value.Visit || slug == CollectionShopRules.Hat) &&
                order.Items.Any(item => item.Slug == slug)) ||
            slug == CollectionShopRules.Hat && CollectionProgress.Has(ledger, slug);
        return CollectionShopRules.CanOffer(slug, obtained, doctorUnlocked: false,
            sale: value.Kind == VisitKind.Sale && (value.Offers & Stock.Coprocessor) != 0,
            hatStock: (value.Offers & Stock.Hat) != 0, productionStock: (value.Offers & Stock.ProductionMachine) != 0);
    }

    private void SupplyAyeVisit(CollectionBusinessContext context, StoreClient client, string visit, bool startSelling)
    {
        if (Pending || !adapter.ClientCurrent(context, client) || IsDepartingMerchant(client)) return;
        var clientKey = client.ReferenceKey();
        if (suppliedAye is { } supplied && supplied.Client == clientKey && supplied.Visit == visit &&
            (supplied.Complete || supplied.GalleryEnabled && !ayeSpaceFreed) &&
            supplied.GalleryEnabled == GalleryContent.Enabled && adapter.IsCurrent(supplied.Context)) return;

        Run(() =>
        {
            var state = Current;
            var value = state.Shops;
            if (value.Visit != visit || !IsAyeSale(client, value) || GiftBlocksTrade(value)) return;
            if (!value.SellingStarted)
            {
                if (!startSelling) return;
                var ledger = CandidateLedger();
                var next = ReadShops(ledger);
                next.SellingStarted = true;
                if (!PublishShops(context, ledger, next)) return;
                outcome = CollectionBusinessOutcome.Unknown;
                if (!adapter.ClientCurrent(context, client)) return;
            }
            var galleryEnabled = GalleryContent.Enabled;
            var goods = galleryEnabled ? AyeGoods.Concat(GalleryCatalog.All.Take(3).Select(model => model.Id)) : AyeGoods;
            var unsold = goods.Where(slug => AyeOfferAvailable(value, state.Ledger, slug)).ToArray();
            if (suppliedAye is not { } previous || previous.Client != clientKey || previous.Visit != visit ||
                !adapter.IsCurrent(previous.Context)) CollectionShops.ConfigureTrade(client);
            ayeSpaceFreed = false;
            var complete = adapter.StockAyeVisit(context, client, visit, unsold);
            if (!adapter.ClientCurrent(context, client)) return;
            if (galleryEnabled) suppliedAye = (context, clientKey, visit, true, complete);
            // On the front-counter-only game version a large display board can
            // remain unplaced. Let the player buy what fits, then resume supply.
            if (!complete && (!galleryEnabled || EmporiumEntry.Instance?.GetAllNonOwnedItem()?.Any(
                item => AyeShopStock.TryReadOffer(item, visit, out _)) != true))
            {
                outcome = CollectionBusinessOutcome.Waiting;
                return;
            }
            if (!galleryEnabled) suppliedAye = (context, clientKey, visit, false, complete);
            if (!client.isIntroduced)
            {
                if (!value.SellingStarted && unsold.Length != 0) client.OnIntroduced();
                else client.isIntroduced = true;
            }
            outcome = complete ? CollectionBusinessOutcome.Committed : CollectionBusinessOutcome.Waiting;
        });
    }

    internal void AyeCounterFreed(GameGridInventory counter)
    {
        if (suppliedAye is not { Complete: false, GalleryEnabled: true } supplied ||
            !ReferenceEquals(counter, EmporiumEntry.Instance?.frontInvinvElement) || !adapter.IsCurrent(supplied.Context)) return;
        var client = adapter.Client(supplied.Context);
        if (client == null || client.ReferenceKey() != supplied.Client) return;
        BusinessWork.Schedule("collection.aye.counter", () =>
        {
            if (!GalleryContent.Enabled || suppliedAye is not { Complete: false } pending || pending.Visit != supplied.Visit ||
                !adapter.ClientCurrent(supplied.Context, client) || IsDepartingMerchant(client)) return false;
            ayeSpaceFreed = true;
            SupplyAyeVisit(supplied.Context, client, supplied.Visit, startSelling: false);
            return false;
        });
    }

    private static CollectionShopsState.Document ReadShops(CollectionLedger.Document ledger) =>
        ledger.Progress.Data.TryGetValue(CollectionShopsState.Key, out var raw) ? CollectionShopsState.Read(raw) : new();

    private bool PublishShops(CollectionBusinessContext context, CollectionLedger.Document ledger, CollectionShopsState.Document value)
    {
        ledger.Progress.Data[CollectionShopsState.Key] = CollectionShopsState.Write(value);
        return PublishLedger(context, ledger);
    }

    private void ExecutePayment()
    {
        var original = payment; if (original == null) return;
        adapter.RequireCurrent(original.Context);
        if (!original.Ready && !original.Paid)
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
        var node = CollectionQuestsState.Read(ledger.Progress.Data, "xiya");
        if (node.Phase != "payment" || node.Receipt != original.Receipt || !node.PaymentAttempted ||
            adapter.State.Items.Any(record => record.Id == node.Goods)) throw new InvalidOperationException("服务器货款凭据变化。");
        node.Phase = "reward"; node.Completed = 1; node.Delivery = null;
        CollectionQuestsState.Write(ledger.Progress.Data, "xiya", node);
        PublishLedger(original.Context, ledger, () => { if (ReferenceEquals(payment, original)) payment = null; });
    }
    private void AdvanceSources()
    {
        if (!adapter.Enabled || advancingSources || executing || publication != null || payment != null || ReceiptPending || !OwnerCurrent() || !adapter.State.Ready) return;
        advancingSources = true;
        try
        {
            // Each Request runs after our source lease is released. A pending
            // physical reward owns its own barrier and can wait durably.
            // Preserve delivery of purchases already paid for in older saves.
            foreach (var purchase in Current.Shops.Purchases.Where(item => item.Phase == "paid").ToArray())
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
    internal void OnPropertyOwned(PlayerStore store)
    {
        ObserveOwnership(store, migrated: false);
        AdvanceOwnership();
    }

    private void ObserveOwnership(PlayerStore store, bool migrated)
    {
        if (!store.IsPropertyPaid || ownership.HasValue || !OwnerCurrent()) return;
        var context = adapter.NativeContext();
        if (context == null || !ReferenceEquals(context.Owner, store)) return;
        ownership = (context, adapter.Day, migrated, false);
    }

    private void AdvanceOwnership(bool fromOpening = false)
    {
        if (ownership is not { } intent || Pending || intent.RetryAtOpening && !fromOpening) return;
        if (!adapter.IsCurrent(intent.Context)) { ownership = null; return; }
        var result = Run(() =>
        {
            if (Current.Shops.PropertyDay >= 0) { outcome = CollectionBusinessOutcome.Committed; return; }
            var ledger = CandidateLedger();
            var next = ReadShops(ledger);
            next.PropertyDay = intent.Day;
            next.FirstSaleDay = CollectionShopRules.FirstSaleDay(intent.Day,
                intent.Migrated && CollectionProgress.Ever(ledger, "fish_ornament"));
            PublishShops(intent.Context, ledger, next);
        });
        if (result == CollectionBusinessOutcome.Committed) ownership = null;
        else if (result is CollectionBusinessOutcome.Failed or CollectionBusinessOutcome.Unknown)
            ownership = (intent.Context, intent.Day, intent.Migrated, true);
    }

    internal void OnOpenDay(PlayerStore store)
    {
        if (!OwnerCurrent()) return;
        var context = adapter.ReadContext();
        if (context == null || !ReferenceEquals(context.Owner, store)) return;
        ObserveOwnership(store, migrated: true);
        opening = new Opening(context, adapter.Day);
        AdvanceOwnership(fromOpening: true);
        AdvanceMerchant();
    }

    private static bool IsDoctor(StoreClient client) => Core.Clean(client.identifier) == "inventor";

    internal void OnDoctorStock()
    {
        var context = adapter.ReadContext();
        if (context == null || !CollectionShopRules.DoctorUnlocked(adapter.Day) || Pending) return;

        // The night shop populates its counter before activating its seller.
        if (context.Owner.playerLocation != PlayerStore.PlayerLocation.INVENTOR &&
            (adapter.Client(context) is not { } client || !IsDoctor(client) || !adapter.ClientCurrent(context, client))) return;
        var state = Current;
        if (DoctorAlreadyBought(state.Shops, state.Ledger) ||
            EmporiumEntry.Instance.GetAllNonOwnedItem().Any(IsUnownedDoctorStock)) return;

        var original = ItemSetup.CreateNew(CollectionHardwareProfiles.DoctorBrokenIdentifier);
        original.SetValue(CollectionShopRules.Price(CollectionShopRules.DoctorOriginal));
        original.EnableTag(DoctorStockTag, false);
        context.Owner.TryAddDirectSellingItemToTable(original, false, false, false, 0);
    }

    private void AdvanceMerchant()
    {
        var intent = opening;
        if (!adapter.Enabled || intent == null || intent.Failed || intent.InProgress || Pending || !adapter.IsCurrent(intent.Context)) return;
        if (intent.Day != adapter.Day) { opening = null; return; }
        var manager = intent.Context.Owner.storeClientManager;
        if (manager?.clientStack == null) return;

        var state = Current;
        var value = state.Shops;
        var saleDue = CollectionShopRules.VisitDue(intent.Day, value.FirstSaleDay);
        var fishPending = FishGiftPending || !state.Ledger.Progress.Data.ContainsKey(FishGiftKey) &&
            !CollectionProgress.Has(state.Ledger, "fish_ornament");
        var giftDue = CollectionShopRules.FishIntroductionDue(intent.Day, value.PropertyDay, fishPending, value.GiftWaitForSale, saleDue);
        var departed = value.Departed || departure is { } left && left.Visit == value.Visit && MerchantDismissalCurrent(left);
        var present = !departed && VisitPresent(intent.Context, manager, value);
        var legacy = value.Kind is VisitKind.LegacyGift or VisitKind.RetiredSale;
        var keepLegacyGift = legacy && present && !value.GiftAttempted && FishGiftPending;
        var mergeLegacySale = saleDue && (keepLegacyGift ||
            value.Kind == VisitKind.RetiredSale && present && MatchesVisit(adapter.Client(intent.Context), value));
        if (legacy && !keepLegacyGift && !mergeLegacySale)
        {
            if (value.Kind == VisitKind.RetiredSale)
                manager.clientStack.RemoveAll(client => MatchesVisit(client, value));
            present = false;
        }
        if (present && !mergeLegacySale)
        {
            if (!value.Queued && !ConfirmMerchantQueue(intent, manager, value, alreadyPresent: true)) return;
            if (keepLegacyGift || value.VisitDay == intent.Day || (!saleDue && !giftDue)) opening = null;
            return;
        }
        if (value.VisitDay == intent.Day && value.Kind is VisitKind.Sale or VisitKind.Gift)
        {
            if (departed || ConfirmMerchantQueue(intent, manager, value, alreadyPresent: false)) opening = null;
            return;
        }
        if (!saleDue && !giftDue) { opening = null; return; }

        var prepared = Run(() =>
        {
            var ledger = CandidateLedger();
            var next = ReadShops(ledger);
            next.VisitDay = intent.Day;
            if (!mergeLegacySale) next.Visit = Guid.NewGuid().ToString("N");
            next.Kind = saleDue ? VisitKind.Sale : VisitKind.Gift;
            next.Queued = mergeLegacySale;
            next.Departed = next.GiftAttempted = next.SellingStarted = false;
            var client = mergeLegacySale ? adapter.Client(intent.Context) : null;
            next.Arrived = client != null && MatchesVisit(client, value) && adapter.ClientCurrent(intent.Context, client);
            next.Offers = next.Arrived ? SaleStockAtArrival(ledger) : Stock.None;
            next.Purchases.RemoveAll(purchase => CollectionShopRules.Replenishes(purchase.Slug));
            next.WholesalePurchases.RemoveAll(order => !order.Items.Any(item => item.Slug == CollectionShopRules.Hat));
            if (giftDue && !ledger.Progress.Data.ContainsKey(FishGiftKey))
                ledger.Progress.Data[FishGiftKey] = FishGiftReserved;
            PublishShops(intent.Context, ledger, next);
        });
        if (prepared == CollectionBusinessOutcome.Committed)
        {
            if (mergeLegacySale)
            {
                opening = null;
                var client = adapter.Client(intent.Context);
                if (client != null) SupplyAyeVisit(intent.Context, client, value.Visit, startSelling: true);
            }
            else if (ConfirmMerchantQueue(intent, manager, Current.Shops, alreadyPresent: false)) opening = null;
        }
        else if (prepared is CollectionBusinessOutcome.Failed or CollectionBusinessOutcome.Unknown) intent.Failed = true;
    }

    private bool VisitPresent(CollectionBusinessContext context, StoreClientManager manager, CollectionShopsState.Document value) =>
        MatchesVisit(adapter.Client(context), value) || manager.clientStack.Any(client => MatchesVisit(client, value));

    private bool ConfirmMerchantQueue(Opening intent, StoreClientManager manager, CollectionShopsState.Document value, bool alreadyPresent)
    {
        intent.InProgress = true;
        try
        {
            var result = Run(() =>
            {
                if (!alreadyPresent)
                {
                    var visitor = CollectionShops.CreateMerchant();
                    visitor.AddTag(VisitTag + value.Visit);
                    manager.AddClient(visitor);
                    adapter.RequireCurrent(intent.Context);
                    if (!VisitPresent(intent.Context, manager, value))
                        throw new InvalidOperationException("原生来客队列未接收收藏商人。");
                }
                if (value.Queued) { outcome = CollectionBusinessOutcome.Committed; return; }
                var ledger = CandidateLedger();
                var next = ReadShops(ledger);
                if (next.Visit != value.Visit) throw new InvalidOperationException("收藏商人访问凭据变化。");
                next.Queued = true;
                PublishShops(intent.Context, ledger, next);
            });
            if (result is CollectionBusinessOutcome.Failed or CollectionBusinessOutcome.Unknown) intent.Failed = true;
            return result == CollectionBusinessOutcome.Committed;
        }
        finally { intent.InProgress = false; }
    }

    internal void ClientStarted(PlayerStore store)
    {
        var context = adapter.ReadContext();
        if (context == null || !ReferenceEquals(store, context.Owner) || !OwnerCurrent()) return;
        var client = adapter.Client(context);
        if (client == null || !CollectionShops.IsMerchant(client) || !adapter.ClientCurrent(context, client)) return;
        ObserveMerchantArrival(context, client);
        AdvanceMerchantObservations();
    }

    private void ObserveMerchantArrival(CollectionBusinessContext context, StoreClient client)
    {
        var state = Current;
        var value = state.Shops;
        if (arrival.HasValue || value.Kind is not (VisitKind.Gift or VisitKind.Sale) || value.VisitDay != adapter.Day ||
            value.Departed || value.Arrived || !MatchesVisit(client, value)) return;
        arrival = (context, value.Visit, value.Kind == VisitKind.Sale ? SaleStockAtArrival(state.Ledger) : Stock.None);
    }

    private Stock SaleStockAtArrival(CollectionLedger.Document ledger)
    {
        var stock = Stock.Coprocessor;
        if (adapter.HatMissed && !CollectionProgress.Has(ledger, CollectionShopRules.Hat)) stock |= Stock.Hat;
        if (ledger.Entries.Any(entry => entry.TypeId == CollectionProgress.Type(CollectionShopRules.DoctorOriginal) && entry.EverIntact))
            stock |= Stock.ProductionMachine;
        return stock;
    }

    internal MerchantDismissal? CaptureMerchantDismissal(PlayerStore store)
    {
        var instance = store.currentClientInstance;
        if (instance == null || !OwnerCurrent()) return null;
        var context = adapter.ReadContext();
        if (context == null || !ReferenceEquals(store, context.Owner)) return null;
        var client = instance.GetClientBlueprint();
        var visit = CollectionShops.IsMerchant(client)
            ? client!.tag?.Find(tag => tag?.StartsWith(VisitTag, StringComparison.Ordinal) == true)?.Substring(VisitTag.Length) : null;
        return new MerchantDismissal(this, context, instance, client, visit ?? "");
    }

    internal bool MerchantDismissalCurrent(MerchantDismissal original) =>
        ReferenceEquals(original.Runtime, this) && adapter.IsCurrent(original.Context) &&
        !ReferenceEquals(original.Context.Owner.currentClientInstance, original.Instance);

    internal void MerchantDismissed(MerchantDismissal original)
    {
        if (original.Client == null || original.Visit.Length == 0 || !MerchantDismissalCurrent(original)) return;
        departure = original;
        AdvanceMerchantObservations();
    }

    internal void PersistMerchantDepartureBeforeSave() => AdvanceMerchantObservations(beforeSave: true);

    private void AdvanceMerchantObservations(bool beforeSave = false)
    {
        if (Pending || beforeSave && departure == null) return;
        if (arrival is { } arrived && !adapter.IsCurrent(arrived.Context)) arrival = null;
        if (departure is { } left && !MerchantDismissalCurrent(left)) departure = null;
        var pendingArrival = beforeSave ? null : arrival;
        var maxDepartureAttempts = beforeSave ? 2 : 1;
        var pendingDeparture = departure != null && departure.PublicationAttempts < maxDepartureAttempts ? departure : null;
        if (!pendingArrival.HasValue && pendingDeparture == null) return;
        var context = pendingArrival?.Context ?? pendingDeparture!.Context;
        if (pendingDeparture != null) pendingDeparture.PublicationAttempts++;
        var result = Run(() =>
        {
            var current = Current.Shops;
            var arrivedNow = pendingArrival.HasValue && !current.Arrived && pendingArrival.Value.Visit == current.Visit;
            var departed = pendingDeparture != null && !current.Departed && pendingDeparture.Visit == current.Visit;
            if (!arrivedNow && !departed)
            { outcome = CollectionBusinessOutcome.Committed; return; }
            var ledger = CandidateLedger();
            var value = ReadShops(ledger);
            if (arrivedNow)
            {
                value.Arrived = true;
                value.Offers = pendingArrival!.Value.Offers;
            }
            if (departed) value.Departed = true;
            PublishShops(context, ledger, value);
        });
        if (result == CollectionBusinessOutcome.Refused)
        {
            if (pendingDeparture != null) pendingDeparture.PublicationAttempts--;
            return;
        }
        if (pendingArrival.HasValue) arrival = null;
        // Keep the observed departure for same-visit admission. Only native
        // save preparation may try its publication a second time.
        if (result == CollectionBusinessOutcome.Committed && ReferenceEquals(departure, pendingDeparture)) departure = null;
    }

    internal void ClientEnded()
    {
        var context = adapter.ReadContext();
        departingContext = context;
        departingClient = context == null ? UiReference.Zero : adapter.Client(context)?.ReferenceKey() ?? UiReference.Zero;
        dialogue.Close(); questGeneration++;
    }

    private void RestoreMerchant()
    {
        var context = adapter.ReadContext();
        if (context == null) return;
        var client = adapter.Client(context);
        if (client != null && CollectionShops.IsMerchant(client) && adapter.ClientCurrent(context, client))
            ObserveMerchantArrival(context, client);
        AdvanceMerchantObservations();
        AdvanceMerchant();
        if (CollectionShops.IsMerchant(client) && Current.Shops.SellingStarted)
            SupplyAyeVisit(context, client!, Current.Shops.Visit, startSelling: false);
    }

    private bool AttachMerchantSale(ref Dialogue root)
    {
        if (Pending || !adapter.State.Ready || !TryMerchantDialogue(root, out var context, out var client)) return false;
        var value = Current.Shops;
        if (!IsAyeSale(client, value) || GiftBlocksTrade(value)) return false;
        var greeting = new Dialogue().SetText(client.displayName, LanguageText.Get("collection.shops.greeting"));
        greeting.isMainDialog = root.isMainDialog;
        var visit = value.Visit;
        greeting.SetEndAction((Action)(() => SupplyAyeVisit(context, client, visit, startSelling: true)));
        root = greeting;
        return true;
    }

    private bool TryMerchantDialogue(Dialogue root, out CollectionBusinessContext context, out StoreClient client)
    {
        context = adapter.ReadContext()!;
        client = context == null ? null! : adapter.Client(context)!;
        if (root == null || client == null || !CollectionShops.IsMerchant(client) ||
            !adapter.ClientCurrent(context, client) || IsDepartingMerchant(client)) return false;
        var dialogue = root.ReferenceKey();
        return dialogue == client.mainDialogue?.ReferenceKey() || dialogue == client.repeatDialogue?.ReferenceKey();
    }

    private bool IsDepartingMerchant(StoreClient client) =>
        departingContext != null && departingClient == client.ReferenceKey() && adapter.IsCurrent(departingContext);

}
