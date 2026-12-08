using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using PCExpansion.Logic.Collection;

namespace PCExpansion;

internal sealed partial class CollectionBusinessAdapter
{
    // COMPAT_REV13_154: REV13 places offers on the counter. REV16 may move the
    // same originals to stock pages. Track one submitted original per SKU for
    // the lifetime of its native client and check its actual custody on retry.
    private static readonly ConditionalWeakTable<StoreClient, Dictionary<string, GameItem>> SubmittedStock = new();

    // The shop supplies the visit's frozen, unpurchased offers after the normal
    // SELL introduction. Native stock pages own offers that do not fit up front.
    internal bool StockAyeVisit(CollectionBusinessContext context, StoreClient client, string visit,
        IReadOnlyList<string> slugs)
    {
        if (!CollectionShops.IsMerchant(client) || client.clientIntent != StoreClient.ClientIntent.SELL ||
            !Guid.TryParseExact(visit, "N", out _) || !client.IsTag(CollectionBusinessRuntime.VisitTag + visit) ||
            !ClientCurrent(context, client)) return false;
        if (slugs.Count == 0) return true;

        var entry = EmporiumEntry.Instance;
        if (entry?.frontInvinvElement == null || entry.backInvinvElement == null) return false;
        var remaining = new HashSet<string>(slugs, StringComparer.Ordinal);
        var submittedStock = SubmittedStock.GetOrCreateValue(client);
        foreach (var item in entry.GetAllNonOwnedItem())
            if (item != null && AyeShopStock.TryReadOffer(item, visit, out var slug)) remaining.Remove(slug);

        foreach (var item in submittedStock.Values)
            // A paging mod can keep the submitted original alive with no parent,
            // including one handed over before the gallery was enabled this visit.
            if ((WorkroomStorage.Contains(item.parentInventory, item) ||
                item.parentInventory == null && item is GameItemElement element && !element.IsDestroyed()) &&
                AyeShopStock.TryReadOffer(item, visit, out var slug))
                remaining.Remove(slug);

        // A real purchase can outlive a failed receipt publication. Preserve
        // that original, including when it has already moved into storage.
        if (remaining.Count != 0)
        {
            foreach (var item in WorkroomStorage.OwnedRoots())
                if (AyeShopStock.TryReadOffer(item, visit, out var slug) && GeneralHelper.IsItemOwned(item))
                    remaining.Remove(slug);
            foreach (var record in State.Items)
                foreach (var node in WorkroomItemCodec.StoredNodes(record.Item))
                    if (AyeShopStock.TryReadStoredOffer(node, visit, out var slug)) remaining.Remove(slug);
        }

        var complete = true;
        foreach (var slug in slugs)
        {
            if (!remaining.Remove(slug)) continue;
            if (!ClientCurrent(context, client)) return false;
            if (OfferAyeItem(context, client, visit, slug, submittedStock)) continue;
            if (!GalleryContent.Enabled || !ClientCurrent(context, client)) return false;
            // Counter space is specific to each shape, including the original
            // coprocessor. Continue the frozen list so a smaller offer can fit.
            complete = false;
        }
        return complete;
    }

    private bool OfferAyeItem(CollectionBusinessContext context, StoreClient client, string visit, string slug,
        Dictionary<string, GameItem> submittedStock)
    {
        var identifier = AyeShopStock.Identifier(slug);
        var candidate = new WorkroomItemCodec.Candidate { Root = ItemSetup.CreateNew(identifier) };
        var item = candidate.Root;
        candidate.Nodes.Add(item);
        var submitted = false;
        try
        {
            if (!ClientCurrent(context, client)) return false;
            if (item.identifier != identifier || item.unitCount != 1)
                throw new InvalidOperationException("阿夜供货工厂未返回约定的单件商品。");
            item.SetValue(GalleryCatalog.Find(identifier)?.Year ?? CollectionShopRules.Price(slug));
            item.EnableTag(AyeShopStock.Tag(visit, slug), false);
            if (!ClientCurrent(context, client)) return false;

            // From this call onward the native method places, holds or
            // discards its own candidate. Avoid a second destruction.
            submittedStock[slug] = item;
            submitted = true;
            if (!context.Owner.TryAddDirectSellingItemToTable(item, false, false, false, 0)) return false;
            if (!ClientCurrent(context, client)) return false;
            if (!WorkroomStorage.Contains(item.parentInventory, item) || GeneralHelper.IsItemOwned(item))
                throw new InvalidOperationException("阿夜的原生供货未确认商品保管。");
            return true;
        }
        finally
        {
            if (!submitted && IsCurrent(context) && item.parentInventory == null)
                WorkroomItemCodec.Destroy(candidate);
        }
    }
}

internal static class AyeShopStock
{
    private const string Prefix = "PCREPAIR_AYE_STOCK_";
    private const string HatId = CollectionProgress.Prefix + CollectionShopRules.Hat;
    private static readonly (string Slug, string Identifier)[] Goods = new (string Slug, string Identifier)[]
    {
        (CollectionShopRules.Hat, HatId),
        (CollectionShopRules.ProductionMachine, ServerRoomMachineCatalog.DoctorProduction),
        (CollectionShopRules.Coprocessor, ServerRoomMiningModel.ArrayCoprocessor)
    }.Concat(GalleryCatalog.All.Take(3).Select(model => (model.Id, model.Id))).ToArray();

    internal static string Tag(string visit, string slug) => Prefix + visit + "_" + slug;
    internal static string Identifier(string slug) =>
        Goods.Single(good => good.Slug == slug).Identifier;

    internal static bool TryReadOffer(GameItem item, string visit, out string slug)
    {
        foreach (var good in Goods)
            if (item.identifier == good.Identifier && item.unitCount == 1 && item.IsTag(Tag(visit, good.Slug)))
            {
                slug = good.Slug;
                return true;
            }
        slug = "";
        return false;
    }

    internal static bool TryReadStoredOffer(WorkroomItemCodec.Node item, string visit, out string slug)
    {
        foreach (var good in Goods)
            if (item.Identifier == good.Identifier && WorkroomMachineAssembly.ActiveTag(item, Tag(visit, good.Slug)))
            {
                slug = good.Slug;
                return true;
            }
        slug = "";
        return false;
    }

    // Only the NPC's unbought original may be discarded as native stock.
    internal static bool IsUnownedHatOffer(GameItem item)
    {
        if (item.identifier != HatId || item.unitCount != 1 || GeneralHelper.IsItemOwned(item)) return false;
        const string suffix = "_" + CollectionShopRules.Hat;
        foreach (var key in item.state.dict.Keys)
            if (key.Length == Prefix.Length + 32 + suffix.Length &&
                key.StartsWith(Prefix, StringComparison.Ordinal) && key.EndsWith(suffix, StringComparison.Ordinal) &&
                Guid.TryParseExact(key.Substring(Prefix.Length, 32), "N", out _) && item.IsTag(key))
                return true;
        return false;
    }
}
