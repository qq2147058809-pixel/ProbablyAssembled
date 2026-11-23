using System;
using PCExpansion.Logic.Npc;

namespace PCExpansion;

internal sealed partial class NpcCommerceRuntime
{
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
            Stock(store, client, UpperBuyerClients.StockTag, "UPPER", () => UpperBuyerRules.Stock(random),
                1, 1, id => ComponentCatalog.Find(id) is { } spec &&
                    spec.Owner.IsCase && spec.Broken && spec.Tier >= 4);
        }
    }
}
