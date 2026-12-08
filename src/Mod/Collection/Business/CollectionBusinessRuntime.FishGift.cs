using System;
using System.Linq;
using PCExpansion.Logic.Collection;
using VisitKind = PCExpansion.CollectionShopsState.VisitKind;

namespace PCExpansion;

internal sealed partial class CollectionBusinessRuntime
{
    internal const string FishGiftKey = "shops.fish-gift";
    // This legacy JSON number now marks a reservation on any scheduled day.
    internal const string FishGiftReserved = "45";
    // Keep the established reward identity for pending day-45 originals.
    internal const string FishGiftSource = "merchant:fish:45";

    internal bool FishGiftPending
    {
        get
        {
            var ledger = Current.Ledger;
            if (!ledger.Progress.Data.TryGetValue(FishGiftKey, out var source) || source != FishGiftReserved) return false;
            var entry = ledger.Entries.SingleOrDefault(value => value.TypeId == CollectionProgress.Type("fish_ornament"));
            return entry == null || entry.SourceId == FishGiftSource && !adapter.Rewards.SourceFinished(entry.TypeId);
        }
    }

    private bool GiftBlocksTrade(CollectionShopsState.Document value) =>
        !value.GiftAttempted && value.GiftAttemptDay != adapter.Day && FishGiftPending;

    private string PendingFishVisit(StoreClient client, CollectionShopsState.Document value)
    {
        if (!CollectionShops.IsMerchant(client) || value.GiftAttemptDay == adapter.Day || !FishGiftPending) return "";
        if (value.Departed || value.GiftAttempted || !MatchesVisit(client, value)) return "";
        var legacy = value.Kind is VisitKind.LegacyGift or VisitKind.RetiredSale;
        return legacy || value.VisitDay == adapter.Day && (value.Kind is VisitKind.Gift or VisitKind.Sale) ? value.Visit : "";
    }

    private bool AttachFishGift(ref Dialogue root)
    {
        if (Pending || !adapter.State.Ready || !TryMerchantDialogue(root, out var context, out var client)) return false;
        var visit = PendingFishVisit(client, Current.Shops);
        if (visit.Length == 0) return false;

        var first = new Dialogue().SetText(client.displayName, LanguageText.Get("collection.fish_gift.line1"));
        var second = new Dialogue().SetText(client.displayName, LanguageText.Get("collection.fish_gift.line2"));
        var third = new Dialogue().SetText(client.displayName, LanguageText.Get("collection.fish_gift.line3"));
        var fourth = new Dialogue().SetText(client.displayName, LanguageText.Get("collection.fish_gift.line4"));
        first.SetNextDialogue(second); second.SetNextDialogue(third); third.SetNextDialogue(fourth);
        first.isMainDialog = root.isMainDialog;
        fourth.SetEndAction((Action)(() => CompleteFishGift(context, client, visit)));
        root = first;
        return true;
    }

    internal RewardOutcome CompleteFishGift(CollectionBusinessContext context, StoreClient client, string visit)
    {
        if (Pending || !adapter.ClientCurrent(context, client)) return RewardOutcome.Refused;
        var value = Current.Shops;
        if (visit.Length == 0 || visit != PendingFishVisit(client, value)) return RewardOutcome.Refused;
        var sells = value.Kind == VisitKind.Sale;
        var staged = Run(() =>
        {
            var ledger = CandidateLedger();
            var next = ReadShops(ledger);
            next.GiftAttemptDay = adapter.Day;
            next.GiftAttempted = true;
            if (next.PropertyDay >= 0) next.GiftWaitForSale = true;
            PublishShops(context, ledger, next);
        });
        if (staged != CollectionBusinessOutcome.Committed)
        {
            if (adapter.IsCurrent(context)) adapter.Notify(LanguageText.Get("collection.fish_gift.failed"));
            return RewardOutcome.Refused;
        }

        var entry = Current.Ledger.Entries.SingleOrDefault(item => item.TypeId == CollectionProgress.Type("fish_ornament"));
        var result = entry == null ? adapter.Rewards.Request("fish_ornament", FishGiftSource) :
            adapter.Rewards.Claim("fish_ornament", FishGiftSource);
        if (!adapter.ClientCurrent(context, client)) return result;
        if (result is not (RewardOutcome.Delivered or RewardOutcome.Waiting) || adapter.Rewards.Pending)
            adapter.Notify(LanguageText.Get("collection.fish_gift.failed"));
        if (sells) SupplyAyeVisit(context, client, visit, startSelling: true);
        else adapter.LeaveGiftVisit(context, client);
        return result;
    }
}
