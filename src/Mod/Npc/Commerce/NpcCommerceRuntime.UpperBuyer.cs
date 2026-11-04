using System;
using PCExpansion.Logic.Npc;

namespace PCExpansion;

internal sealed partial class NpcCommerceRuntime
{
    internal void RestoreUpperBuyer(PlayerStore store)
    {
        try
        {
            RequireOwner(store);
            var client = store.currentClientInstance?.GetClientBlueprint();
            if (store.isClientArrived && UpperBuyerClients.IsBuyer(client)) StockUpperBuyer(store, client!);
        }
        catch (Exception ex) { Core.Log?.Error("读档后恢复上城区电脑收购商失败：" + ex); }
    }

    internal void StockUpperBuyer(PlayerStore store, StoreClient client)
    {
        try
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
        catch (Exception ex) { Core.Log?.Error("上城区电脑收购商上柜失败：" + ex); }
    }
}
