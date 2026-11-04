using System;
using System.Collections.Generic;
using PCExpansion.Logic.Npc;

namespace PCExpansion;

/// <summary>Stable native upper buyer identity, fresh visitor construction and registration.</summary>
internal static class UpperBuyerClients
{
    internal const string Id = "pcrepair.upper_computer_buyer";
    internal const string SpriteKey = "pcrepair.upper_computer_buyer_sprite";
    internal const string ClientTag = "PCREPAIR_UPPER_COMPUTER_BUYER";
    internal const string PurchaseTag = "PCREPAIR_UPPER_BUYER_PURCHASABLE";
    internal const string StockTag = "PCREPAIR_UPPER_BUYER_STOCK";
    internal const string ShowcaseType = "PCREPAIR_COMPUTER_BUYER";

    internal static bool IsBuyer(StoreClient? client) =>
        client != null && (client.IsTag(ClientTag) || Core.Clean(client.identifier) == Id);

    private static StoreClient CreateSafely()
    {
        try { return Create(); }
        catch (Exception ex)
        {
            Core.Log?.Error("创建上城区电脑收购商失败，回退原版上城区访客：" + ex);
            return StoreClientList.CreateUpperLowerVisitorLuxury();
        }
    }

    internal static StoreClient Create()
    {
        var client = StoreClientList.CreateUpperLowerVisitorLuxury();
        if (client == null) throw new InvalidOperationException("原版上城区访客模板创建失败。");

        // 与装机佬使用同一固定原版尺寸和锚点，避免随机模板改变显示参照。
        var portraitReference = SpriteDict.Instance?.GetSprite("wanted3");
        if (portraitReference != null)
            ItemSprites.SetPortraitReference(SpriteKey, portraitReference);

        client.identifier = Id;
        client.displayName = LanguageText.Get("text.e7abf8ee21e9");
        client.realName = client.displayName;
        client.spriteName = SpriteKey;
        client.clientFaction = StoreClient.FACTION_UPPER;
        client.clientIntent = StoreClient.ClientIntent.SELLNBUY;
        client.isMainDialogueStarted = false;
        client.AddTag(ClientTag);

        UpperBuyerTrading.ConfigurePurchaseRules(client);
        ApplyBuyerBudget(client);
        ConfigureDialogue(client);
        return client;
    }

    private static void ApplyBuyerBudget(StoreClient client)
    {
        var budget = UpperBuyerRules.Budget(WorkroomMachineAssembly.MaximumMachineValue(5));
        client.SetBudget(budget);
        client.OverrideBudget(budget);
        client.clientCash = budget;
        client.useClientBudget = true;
        client.budgetConversionRate = 1;
    }

    private static void ConfigureDialogue(StoreClient client)
    {
        var greeting = new Dialogue()
            .SetText(client.displayName, LanguageText.Get("text.da4324746524") );
        var offer = new Dialogue()
            .SetText(client.displayName, LanguageText.Get("text.8d59d9e16dff") );
        greeting.isMainDialog = true;
        greeting.SetNextDialogue(offer);
        client.mainDialogue = greeting;
        client.isMainDialogueStarted = false;
        client.placedWrongItemWhenSellingToDialogue = new Dialogue().SetText(client.displayName,
            LanguageText.Get("text.c9eaa60d077e") );
        client.placeRightItemWhenSellingToDialogue = new Dialogue().SetText(client.displayName,
            LanguageText.Get("text.bb9a3627859b") );
    }

    internal static void EnsureRegistered()
    {
        var registry = StoreClientListDict.storeClientDict;
        if (registry == null)
        {
            registry = new System.Collections.Generic.Dictionary<string, System.Func<StoreClient>>();
            StoreClientListDict.storeClientDict = registry;
        }
        registry[Id] = (Func<StoreClient>)CreateSafely;
    }
}
