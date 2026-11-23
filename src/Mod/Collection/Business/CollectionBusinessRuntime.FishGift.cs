using System;
using System.Linq;
using PCExpansion.Logic.Collection;

namespace PCExpansion;

internal sealed partial class CollectionBusinessRuntime
{
    internal const string FishGiftKey = "shops.fish-gift";
    internal const string FishGiftSource = "merchant:fish:45";
    private const string FishAttemptTag = "PCREPAIR_FISH_GIFT_ATTEMPT_";

    internal bool FishGiftPending
    {
        get
        {
            var ledger = Current.Ledger;
            if (!ledger.Progress.Data.TryGetValue(FishGiftKey, out var source) || source != "45") return false;
            var entry = ledger.Entries.SingleOrDefault(value => value.TypeId == CollectionProgress.Type("fish_ornament"));
            return entry == null || entry.SourceId == FishGiftSource && !adapter.Rewards.SourceFinished(entry.TypeId);
        }
    }

    private bool AttachFishGift(ref Dialogue root)
    {
        if (root == null || Pending || !adapter.State.Ready || !FishGiftPending) return false;
        var context = adapter.ReadContext();
        if (context == null) return false;
        var client = adapter.Client(context);
        var visit = Current.Shops.Visit;
        if (client == null || !CollectionShops.IsMerchant(client) || !adapter.ClientCurrent(context, client) ||
            !client.IsTag(VisitTag + visit) || client.IsTag(FishAttemptTag + visit) ||
            client.mainDialogue == null || root.ReferenceKey() != client.mainDialogue.ReferenceKey()) return false;

        CloseShop();
        var first = new Dialogue().SetText(client.displayName, LanguageText.Get("collection.fish_gift.line1"));
        var second = new Dialogue().SetText(client.displayName, LanguageText.Get("collection.fish_gift.line2"));
        var third = new Dialogue().SetText(client.displayName, LanguageText.Get("collection.fish_gift.line3"));
        var fourth = new Dialogue().SetText(client.displayName, LanguageText.Get("collection.fish_gift.line4"));
        first.SetNextDialogue(second); second.SetNextDialogue(third); third.SetNextDialogue(fourth);
        first.isMainDialog = true;
        fourth.SetEndAction((Action)(() => CompleteFishGift(context, client, visit)));
        client.mainDialogue = first; client.repeatDialogue = first; root = first;
        return true;
    }

    internal RewardOutcome CompleteFishGift(CollectionBusinessContext context, StoreClient client, string visit)
    {
        // The callback belongs to this actual visit. Repeated callbacks and old
        // dialogues cannot consume another visit's gift or a different save.
        if (!adapter.ClientCurrent(context, client) || Pending || !CollectionShops.IsMerchant(client) ||
            visit != Current.Shops.Visit || !client.IsTag(VisitTag + visit) ||
            client.IsTag(FishAttemptTag + visit) || !FishGiftPending) return RewardOutcome.Refused;
        client.AddTag(FishAttemptTag + visit);
        var entry = Current.Ledger.Entries.SingleOrDefault(value => value.TypeId == CollectionProgress.Type("fish_ornament"));
        var result = entry == null ? adapter.Rewards.Request("fish_ornament", FishGiftSource) :
            adapter.Rewards.Claim("fish_ornament", FishGiftSource);
        // Full desks retain the one pending snapshot. No automatic delivery
        // runs after departure; only another scheduled merchant may claim it.
        if ((result is RewardOutcome.Delivered or RewardOutcome.Waiting) && !adapter.Rewards.Pending)
            adapter.LeaveGiftVisit(context, client);
        else adapter.Notify(LanguageText.Get("collection.fish_gift.failed"));
        return result;
    }
}