using System;
using HarmonyLib;

namespace PCExpansion;

// The remaining same-name contract is the actual stateless native definition.
// No payment, visit, UI or recovery state is kept by this type.
internal static class CollectionShops
{
    internal const string MerchantId = "pcrepair.collection_merchant";
    internal const string MerchantSpriteKey = "pcrepair.collection_merchant_sprite";
    internal static bool IsMerchant(StoreClient? client) => client != null && Core.Clean(client.identifier) == MerchantId;
    internal static StoreClient CreateMerchant()
    {
        var client = StoreClientList.CreateScavGeneral() ?? throw new InvalidOperationException("收藏商人业务模板不可用。");
        client.identifier = MerchantId; client.displayName = Text("name"); client.realName = client.displayName;
        var portrait = SpriteDict.Instance?.GetSprite("wanted3");
        if (portrait != null) ItemSprites.SetPortraitReference(MerchantSpriteKey, portrait);
        client.spriteName = MerchantSpriteKey;
        ConfigureTrade(client);
        var greeting = new Dialogue().SetText(client.displayName, Text("greeting")); greeting.isMainDialog = true;
        greeting.SetStartAction((System.Action)(Action)(() =>
        {
            var owner = WorkroomDriver.Current?.CollectionBusiness;
            if (owner == null) return;
            { var store = NativeGameAccess.ExistingStore; if (store != null) owner.ClientStarted(store); }
        }));
        client.mainDialogue = greeting; client.repeatDialogue = greeting;
        client.isIntroduced = false; client.isMainDialogueStarted = false;
        return client;
    }
    internal static void ConfigureTrade(StoreClient client)
    {
        client.clientIntent = StoreClient.ClientIntent.SELL;
        client.isBargainAvailable = true;
        client.isMultiBuyDisabled = false;
        client.isOfferWholesale = false;
    }

    private static string Text(string key) => LanguageText.Get("collection.shops." + key);
    [HarmonyPatch(typeof(SpriteDict), nameof(SpriteDict.GetSprite), new[] { typeof(string) })]
    private static class Portrait
    {
        private static bool Prefix(string key, ref UnityEngine.Sprite __result)
        {
            if (Core.Clean(key) != MerchantSpriteKey) return true;
            var portrait = ItemSprites.Get(MerchantSpriteKey); if (portrait == null) return true;
            __result = portrait; return false;
        }
    }
}
