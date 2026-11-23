using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

internal static class ProductionSupplyVisitors
{
    internal const string MaterialsId = "pcrepair.production_material_supplier", DiesId = "pcrepair.production_die_supplier";
    internal static bool IsSupplier(StoreClient? client) => client != null && client.identifier is MaterialsId or DiesId;
    internal static StoreClient Create(ProductionSupplyChannel channel)
    {
        var client = StoreClientList.CreateScavGeneral();
        if (channel == ProductionSupplyChannel.Materials)
        {
            // Native spacers share the scav portrait pool and lower-level reputation.
            client.clientFaction = StoreClient.FACTION_LOWER;
        }
        else
        {
            client.spriteName = SpriteDict.GetRandomUpperSpriteName();
            client.clientFaction = StoreClient.FACTION_UPPER;
        }
        client.identifier = channel == ProductionSupplyChannel.Materials ? MaterialsId : DiesId;
        client.displayName = channel == ProductionSupplyChannel.Materials
            ? LanguageText.Get("production.supply.material_supplier") : LanguageText.Get("production.supply.die_supplier");
        client.realName = client.displayName;
        client.clientIntent = StoreClient.ClientIntent.SELL;
        client.isOfferWholesale = true; client.wholesaleDiscount = 0;
        client.AddBasicDialog(); client.isIntroduced = false;
        // The template's introduction must never generate its random scavenger
        // stock while the saved order is waiting for its runtime binding.
        client.mainDialogue = new Dialogue().SetText(client.displayName, LanguageText.Get("production.supply.trade"));
        client.mainDialogue.isMainDialog = true; client.isMainDialogueStarted = false;
        return client;
    }
    internal static void EnsureRegistered()
    {
        StoreClientListDict.storeClientDict[MaterialsId] = () => Create(ProductionSupplyChannel.Materials);
        StoreClientListDict.storeClientDict[DiesId] = () => Create(ProductionSupplyChannel.Dies);
    }
    internal static string Name(string id) => id switch
    {
        "common_electronic" => LanguageText.Get("material.common_electronic"),
        "wire" => LanguageText.Get("material.wire"),
        "printer_plastic" => LanguageText.Get("material.printer_plastic"),
        "scrap_metal" => LanguageText.Get("material.scrap_metal"),
        "nuts_metal" => LanguageText.Get("material.nuts_metal"),
        "metal_ingot" => LanguageText.Get("material.metal_ingot"),
        _ => ProductionSupplyItems.Name(id)
    };
    internal static void Configure(StoreClient client, IReadOnlyList<ProductionSupplyRules.Order> orders)
    {
        var first = orders[0];
        var greeting = new Dialogue().SetText(client.displayName, orders.Count == 1
            ? LanguageText.Get("production.supply.arrival", Name(first.ItemId), first.Quantity - first.Purchased, first.UnitPrice)
            : LanguageText.Get("production.supply.basket_arrival"));
        greeting.isMainDialog = true;
        var trade = new Dialogue().SetText(client.displayName, orders.Any(order => !order.LooseStock) ?
            LanguageText.Get("production.supply.crate_trade") : LanguageText.Get("production.supply.trade"));
        greeting.SetNextDialogue(trade);
        NpcCommerceRuntime.BindIntroduction(client, greeting, trade, static (_, visitor) => visitor.OnIntroduced());
        client.mainDialogue = greeting; client.isMainDialogueStarted = false;
    }
    internal static string Reason(string reason) => reason switch
    {
        "quantity" => LanguageText.Get("production.supply.invalid_quantity"),
        "cooldown" => LanguageText.Get("production.supply.cooldown"),
        "pending" => LanguageText.Get("production.supply.pending"),
        "known" => LanguageText.Get("production.supply.known"),
        "cash" or "missing_cash" => LanguageText.Get("production.supply.cash"),
        _ => LanguageText.Get("production.supply.unavailable")
    };
}
