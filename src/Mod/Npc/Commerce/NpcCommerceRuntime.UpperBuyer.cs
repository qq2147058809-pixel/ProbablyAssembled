using System.Collections.Generic;
using PCExpansion.Logic.Npc;

namespace PCExpansion;

internal sealed partial class NpcCommerceRuntime
{
    private const string GalleryBoxGroup = "UPPER_GALLERY_BOX";
    private StoreClient? waitingGalleryClient;

    internal void RestoreUpperBuyer(PlayerStore store)
    {
        {
            RequireOwner(store);
            var client = store.currentClientInstance?.GetClientBlueprint();
            if (store.isClientArrived && UpperBuyerClients.IsBuyer(client)) StockUpperBuyer(store, client!);
        }
    }

    internal void StockUpperBuyer(PlayerStore store, StoreClient client)
    {
        {
            RequireOwner(store);
            if (!UpperBuyerClients.IsBuyer(client) ||
                store.currentClientInstance?.GetClientBlueprint()?.ReferenceKey() != client.ReferenceKey()) return;
            UpperBuyerTrading.ConfigurePurchaseRules(client);
            // Fresh construction grants the budget. Loading or re-entering this
            // visit restores its rules and fixed stock plan, never its spent cash.
            if (stocking) return;
            waitingGalleryClient = null;
            Stock(store, client, UpperBuyerClients.StockTag, "UPPER", () => UpperBuyerRules.Stock(random),
                1, 1, id => ComponentCatalog.Find(id) is { } spec &&
                    spec.Owner.IsCase && spec.Broken && spec.Tier >= 4);
            if (GalleryContent.Enabled)
                Stock(store, client, GalleryCommerce.BoxStock, GalleryBoxGroup,
                    () => new List<string> { GalleryCatalog.BoxId }, 1, 1, id => id == GalleryCatalog.BoxId);
        }
    }

    // An already-arrived seller keeps the frozen visit plan when the add-on registers late.
    internal void GalleryEnabled()
    {
        var store = owner;
        if (store == null || !OwnerCurrent || !store.isClientArrived) return;
        var client = store.currentClientInstance?.GetClientBlueprint();
        if (!UpperBuyerClients.IsBuyer(client)) return;
        waitingGalleryClient = client;
        ScheduleGalleryStock(store, client!);
    }

    internal void GalleryCounterFreed(GameGridInventory counter)
    {
        var visitor = waitingGalleryClient;
        if (visitor == null || !ReferenceEquals(counter, EmporiumEntry.Instance?.frontInvinvElement)) return;
        var store = owner;
        if (store == null || !OwnerCurrent || !store.isClientArrived ||
            !ReferenceEquals(store.currentClientInstance?.GetClientBlueprint(), visitor))
        {
            waitingGalleryClient = null;
            return;
        }
        ScheduleGalleryStock(store, visitor);
    }

    private void ScheduleGalleryStock(PlayerStore store, StoreClient visitor)
    {
        var epoch = driver.Storage.State.Epoch;
        // Expel also runs during SwapInv and cash callbacks. Refill only after
        // the native cart is finished and only for the original waiting visit.
        BusinessWork.Schedule("npc.gallery.counter", () =>
        {
            if (GalleryContent.Enabled && ReferenceEquals(visitor, waitingGalleryClient) && OwnerCurrent &&
                ReferenceEquals(store, owner) && driver.Storage.State.Epoch == epoch && store.isClientArrived &&
                ReferenceEquals(store.currentClientInstance?.GetClientBlueprint(), visitor))
                StockUpperBuyer(store, visitor);
            return false;
        });
    }
}
