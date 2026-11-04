using System;
using System.Collections.Generic;
namespace PCExpansion;

internal static class NpcSupplier
{
    internal const string SellerId = "pcrepair.computer_material_seller";
    internal const string ThiefId = "pcrepair.computer_parts_thief";
    private const string ClientTag = "PCREPAIR_COMPUTER_MATERIAL_SELLER";
    internal const string StockTag = "PCREPAIR_COMPUTER_MATERIAL_STOCK";
    private const string ThiefTag = "PCREPAIR_COMPUTER_PARTS_THIEF";
    internal static bool IsSupplier(StoreClient? client) =>
        client != null && IsSupplierId(Core.Clean(client.identifier));

    internal static bool IsSupplierId(string id) => id == SellerId || id == ThiefId;

    internal static bool IsThief(StoreClient client) => Core.Clean(client.identifier) == ThiefId;

    internal static StoreClient Create(string id)
    {
        if (!IsSupplierId(id)) throw new ArgumentOutOfRangeException(nameof(id));
        var thief = id == ThiefId;
        // 保留各自模板的随机原版立绘、阵营、议价及批发字段。
        var client = thief ? StoreClientList.CreateThief() : StoreClientList.CreateScavGeneral();
        if (client == null) throw new InvalidOperationException("原版电脑供应者模板创建失败。");
        client.identifier = id;
        client.displayName = LanguageText.Get(thief ? "supplier.thief.name" : "text.49330d42c7bc");
        client.realName = client.displayName;
        client.clientIntent = StoreClient.ClientIntent.SELL;
        client.AddTag(thief ? ThiefTag : ClientTag);
        client.AddBasicDialog();
        ConfigureDialogue(client);
        client.isIntroduced = false;
        return client;
    }

    internal static void ConfigureDialogue(StoreClient client)
    {
        // 替换模板库存回调，避免原版杂货混入专属供应者库存。
        var thief = IsThief(client);
        var greeting = new Dialogue().SetText(client.displayName,
            LanguageText.Get(thief ? "supplier.thief.greeting" : "text.47b2c0f573a3"));
        var offer = new Dialogue().SetText(client.displayName,
            LanguageText.Get(thief ? "supplier.thief.offer" : "text.055f6bdf0038"));
        greeting.isMainDialog = true;
        greeting.SetNextDialogue(offer);
        NpcCommerceRuntime.BindIntroduction(client, greeting, offer,
            static (runtime, visitor) => runtime.IntroduceSupplier(visitor));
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
        registry[SellerId] = SellerFactory;
        registry[ThiefId] = ThiefFactory;
    }

    private static readonly Func<StoreClient> SellerFactory = () => Create(SellerId);
    private static readonly Func<StoreClient> ThiefFactory = () => Create(ThiefId);
}
