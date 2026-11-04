using System;
using System.Collections.Generic;

namespace PCExpansion;

/// <summary>Stable identity and native construction of the ordinary security merchant.</summary>
internal static class SecurityMerchantClients
{
    internal const string Id = "pcrepair.security_seizure_merchant";
    internal const string SpriteKey = "pcrepair.jiang_bai_sprite";
    internal const string ClientTag = "PCREPAIR_SECURITY_SEIZURE_MERCHANT";
    internal const string StockTag = "PCREPAIR_SECURITY_SEIZURE_STOCK";

    internal static bool IsMerchant(StoreClient? client) => client != null &&
        (client.IsTag(ClientTag) || Core.Clean(client.identifier) == Id);

    internal static StoreClient Create()
    {
        // 普通商贩模板提供交易行为；不继承治安官的盘查和抓捕动作。
        var client = StoreClientList.CreateScavGeneral()
            ?? throw new InvalidOperationException("江白商贩模板创建失败。");
        var portrait = SpriteDict.Instance?.GetSprite("wanted3");
        if (portrait != null) ItemSprites.SetPortraitReference(SpriteKey, portrait);
        client.identifier = Id;
        client.displayName = LanguageText.Get("security.merchant.name");
        client.realName = client.displayName;
        client.spriteName = SpriteKey;
        client.clientFaction = StoreClient.FACTION_SECURITY;
        client.clientIntent = StoreClient.ClientIntent.SELL;
        client.AddTag(ClientTag);
        client.AddBasicDialog();
        ConfigureDialogue(client);
        client.isIntroduced = false;
        return client;
    }

    internal static void ConfigureDialogue(StoreClient client)
    {
        var greeting = new Dialogue().SetText(client.displayName,
            LanguageText.Get("security.merchant.greeting"));
        var offer = new Dialogue().SetText(client.displayName,
            LanguageText.Get("security.merchant.offer"));
        var question = new Dialogue().SetText(client.displayName,
            LanguageText.Get("security.merchant.question"));
        greeting.isMainDialog = true;
        greeting.SetNextDialogue(offer);
        offer.SetNextDialogue(question);
        NpcCommerceRuntime.BindIntroduction(client, greeting, question, (runtime, visitor) => runtime.IntroduceSecurity(visitor));
        client.mainDialogue = greeting;
        client.isMainDialogueStarted = false;
    }

    internal static void EnsureRegistered()
    {
        var registry = StoreClientListDict.storeClientDict;
        if (registry == null)
        {
            registry = new System.Collections.Generic.Dictionary<string, System.Func<StoreClient>>();
            StoreClientListDict.storeClientDict = registry;
        }
        registry[Id] = (Func<StoreClient>)Create;
    }
}
