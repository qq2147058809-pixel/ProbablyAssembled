using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Npc;

namespace PCExpansion;

/// <summary>Native assembler identities and process-wide factory registration; no session or stock ownership.</summary>
internal static class AssemblerClients
{
    internal const string LowerId = "pcrepair.lower_assembler";
    internal const string LowerSpriteKey = "pcrepair.lower_assembler_sprite";
    internal const string LowerClientTag = "PCREPAIR_LOWER_ASSEMBLER";
    internal const string PurchaseTag = "PCREPAIR_ASSEMBLER_PURCHASABLE";
    internal const string LowerStockTag = "PCREPAIR_LOWER_ASSEMBLER_STOCK";
    internal const string PhoneId = "pcrepair.phone_assembler";
    internal const string PhoneSpriteKey = "pcrepair.phone_assembler_sprite";
    internal const string PhoneClientTag = "PCREPAIR_PHONE_ASSEMBLER";
    internal const string PhoneStockTag = "PCREPAIR_PHONE_ASSEMBLER_STOCK";
    internal const long PhoneNumber = 504;
    internal const int PhoneBudget = 18000;
    internal const string UnlockKey = "pcrepair.phone_assembler.unlocked";
    internal const string LastScheduledDayKey = "pcrepair.lower_assembler.last_scheduled_day";
    internal const string LastVisitedDayKey = "pcrepair.lower_assembler.last_visited_day";
    internal const string ShowcaseType = "PCREPAIR_LOWER_ASSEMBLER_SHOWCASE";
    private const string DialogId = "pcrepair_phone_assembler";
    private static int AssemblerBudget => CalculateAssemblerBudget();
    private static bool spawnWeightRegistered;
    internal static bool IsPhoneAssembler(StoreClient? client) =>
        client != null && (client.IsTag(PhoneClientTag) || Core.Clean(client.identifier) == PhoneId);

    internal static StoreClient CreateLowerLevelAssembler()
    {
        var client = StoreClientList.CreateUpperLowerVisitor();
        if (client == null) throw new InvalidOperationException("原版下城区访客模板创建失败。");

        // 采用固定的原版下城区立绘参照，高清源图也保持原版显示尺寸和锚点。
        var portraitReference = SpriteDict.Instance?.GetSprite("wanted3");
        if (portraitReference != null)
            ItemSprites.SetPortraitReference(LowerSpriteKey, portraitReference);

        client.identifier = LowerId;
        client.displayName = LanguageText.Get("text.a36d8a69388a");
        client.realName = client.displayName;
        client.spriteName = LowerSpriteKey;
        client.clientFaction = StoreClient.FACTION_LOWER;
        client.clientIntent = StoreClient.ClientIntent.SELLNBUY;
        AssemblerTrading.ConfigurePurchaseRules(client);
        client.isMainDialogueStarted = false;
        client.isNoContributeToEvidence = true;
        ApplyAssemblerBudget(client);
        client.AddTag(LowerClientTag);
        ConfigureAppearanceDialogue(client);
        return client;
    }

    internal static void ApplyAssemblerBudget(StoreClient client, int budgetOverride = 0)
    {
        var budget = budgetOverride > 0 ? budgetOverride : AssemblerBudget;
        client.SetBudget(budget);
        client.OverrideBudget(budget);
        client.clientCash = budget;

        client.useClientBudget = true;
        client.budgetConversionRate = 1;
    }

    private static int CalculateAssemblerBudget()
    {
        var caseType = Array.Find(ComponentCatalog.All, type => type.IsCase);
        long fullT3Value = caseType == null ? 0 : ComponentCatalog.ValueFor(caseType, 3, false);

        // 按实际插槽数量计算满配 T3 机，而不是只按每类配件各一件估算。
        foreach (var slot in CaseContents.SlotTags)
        {
            var type = Array.Find(ComponentCatalog.All, candidate => !candidate.IsCase && candidate.Tag == slot);
            if (type != null) fullT3Value += ComponentCatalog.ValueFor(type, 3, false);
        }
        fullT3Value = Math.Max(fullT3Value, WorkroomMachineAssembly.MaximumMachineValue(3));

        return AssemblerCommerceRules.Budget(fullT3Value);
    }

    private static void ConfigureAppearanceDialogue(StoreClient client)
    {
        var greeting = new Dialogue()
            .SetText(client.displayName, LanguageText.Get("text.723b3b1739c9") );
        var buyLine = new Dialogue()
            .SetText(client.displayName, LanguageText.Get("text.3f2ae7609f09") );

        greeting.isMainDialog = true;
        greeting.SetNextDialogue(buyLine);
        client.mainDialogue = greeting;
        client.isMainDialogueStarted = false;
        AssemblerTrading.ConfigureTradeDialogue(client);
    }

    private static System.Func<StoreClient> Factory() =>
        (Func<StoreClient>)CreateLowerLevelAssemblerSafely;

    private static StoreClient CreateLowerLevelAssemblerSafely()
    {
        try { return CreateLowerLevelAssembler(); }
        catch (Exception ex)
        {
            Core.Log?.Error("[下层装机佬] 创建下层装机佬失败，回退普通下城区访客：" + ex);
            return StoreClientList.CreateUpperLowerVisitor();
        }
    }

    internal static bool IsLowerAssembler(StoreClient? client) =>
        client != null && (client.IsTag(LowerClientTag) || Core.Clean(client.identifier) == LowerId);

    internal static bool IsAssembler(StoreClient? client) =>
        IsLowerAssembler(client) || IsPhoneAssembler(client);

    internal static void RegisterSpawnWeight()
    {
        if (spawnWeightRegistered) return;
        try
        {
            var factory = Factory();
            var registry = StoreClientListDict.storeClientDict;
            if (registry == null)
            {
                registry = new System.Collections.Generic.Dictionary<string, System.Func<StoreClient>>();
                StoreClientListDict.storeClientDict = registry;
            }
            registry[LowerId] = factory;

            var injected = 0;
            injected += InjectPool("常规访客", StoreClientList.generalPool);
            injected += InjectPool("上城区访客", StoreClientList.upperLevelPool);
            injected += InjectPool("黑市访客", StoreClientList.blackMarketPool);
            injected += InjectWeightedGroup("买家", StoreClientList.buyClientList,
                StoreClientList.buyClientListProba);
            injected += InjectWeightedGroup("卖家", StoreClientList.sellClientList,
                StoreClientList.sellClientListProba);

            if (injected > 0)
            {
                spawnWeightRegistered = true;
                Core.Debug("[深空装机] 下层装机佬已加入客户权重表，权重按下城区化学家配置复制；注册组数=" + injected + "。");
            }
            else
            {
                Core.Log?.Warning("下层装机佬暂未找到下城区化学家权重项，将在下一次生成客户时重试。");
            }
        }
        catch (Exception ex)
        {
            Core.Log?.Error("[下层装机佬] 注册下层装机佬出现概率失败：" + ex);
        }
    }

    private static int InjectPool(string name, RandomClientPool pool)
    {
        var weights = new long[3];
        var found = false;
        foreach (var entry in pool.entries)
        {
            var method = Core.Clean(entry.create?.Method?.Name);
            if (method.Contains("CreateLowerLevelAssembler", StringComparison.Ordinal)) return 0;
            if (!method.Contains("CreateLowerLevelChemist", StringComparison.Ordinal)) continue;
            if (entry.tierWeights == null || entry.tierWeights.Length != weights.Length)
                throw new InvalidOperationException("正式访客权重阶段数不符：" + name);
            found = true;
            for (var i = 0; i < weights.Length; i++) weights[i] += entry.tierWeights[i];
        }
        if (!found) return 0;
        pool.Add(Factory(), (int)Math.Clamp(weights[0], 1L, int.MaxValue),
            (int)Math.Clamp(weights[1], 1L, int.MaxValue), (int)Math.Clamp(weights[2], 1L, int.MaxValue));
        return 1;
    }

    private static int InjectWeightedGroup(string name,
        System.Collections.Generic.List<System.Func<StoreClient>>? clients,
        params System.Collections.Generic.List<int>?[] weightsByProgression)
    {
        if (clients == null || clients.Count == 0) return 0;
        var chemistIndexes = new List<int>();
        var alreadyAdded = false;
        for (var i = 0; i < clients.Count; i++)
        {
            var methodName = Core.Clean(clients[i]?.Method?.Name);
            if (methodName.Contains("CreateLowerLevelChemist", StringComparison.Ordinal))
                chemistIndexes.Add(i);
            if (methodName.Contains("CreateLowerLevelAssembler", StringComparison.Ordinal))
                alreadyAdded = true;
        }
        if (chemistIndexes.Count == 0 || alreadyAdded) return 0;

        foreach (var weights in weightsByProgression)
        {
            if (weights == null || weights.Count != clients.Count)
            {
                Core.Log?.Warning("下层装机佬跳过权重组「" + name + "」：客户列表与权重列表长度不一致。");
                return 0;
            }
        }

        clients.Add(Factory());
        foreach (var weights in weightsByProgression)
        {
            long total = 0;
            foreach (var index in chemistIndexes) total += weights![index];
            weights!.Add((int)Math.Clamp(total, 1L, int.MaxValue));
        }
        Core.Debug("下层装机佬加入权重组「" + name + "」，匹配化学家候选数=" + chemistIndexes.Count + "。");
        return 1;
    }

    internal static bool IsPhoneContact(StorePhoneClient? client) =>
        client != null && Core.Clean(client.locID) == PhoneId;

    private static StorePhoneClient CreatePhoneContact()
    {
        var contact = new StorePhoneClient
        {
            phoneClientType = StorePhoneClient.PhoneClientType.Supplier,
            phoneState = StorePhoneClient.PhoneState.Regular,
            displayName = LanguageText.Get("text.e419ca83983b"),
            locID = PhoneId,
            dialogFuncId = DialogId,
            cooldownDuration = 3,
            currentCooldown = 0,
            dialedBefore = false,
        };
        return contact;
    }

    internal static StorePhoneClient EnsurePhoneContact(
        System.Collections.Generic.Dictionary<long, StorePhoneClient>? contacts)
    {
        if (contacts == null) throw new InvalidOperationException("原版电话联系人字典尚未初始化。");
        if (contacts.ContainsKey(PhoneNumber))
        {
            var existing = contacts[PhoneNumber];
            if (!IsPhoneContact(existing))
                throw new InvalidOperationException("0504 已被原版或其他联系人占用，未覆盖既有电话联系人。");
            existing.displayName = LanguageText.Get("text.e419ca83983b");
            existing.dialogFuncId = DialogId;
            existing.cooldownDuration = 3;
            return existing;
        }

        var contact = CreatePhoneContact();
        contacts.Add(PhoneNumber, contact);
        Core.Debug("[深空装机] 已将装机佬注册到原版电话簿（0504，冷却 3 天）。");
        return contact;
    }

    internal static StoreClient CreatePhoneAssembler()
    {
        var client = StoreClientList.CreateUpperLowerVisitor();
        if (client == null) throw new InvalidOperationException("原版访客模板创建失败。");

        var reference = SpriteDict.Instance?.GetSprite("wanted3");
        if (reference != null)
            ItemSprites.SetPortraitReference(PhoneSpriteKey, reference);

        client.identifier = PhoneId;
        client.displayName = LanguageText.Get("text.e419ca83983b");
        client.realName = client.displayName;
        client.spriteName = PhoneSpriteKey;
        client.clientFaction = StoreClient.FACTION_LOWER;
        client.clientIntent = StoreClient.ClientIntent.SELLNBUY;
        client.isMainDialogueStarted = false;
        client.isNoContributeToEvidence = true;
        client.AddTag(PhoneClientTag);
        AssemblerTrading.ConfigurePurchaseRules(client);
        AssemblerTrading.ConfigureTradeDialogue(client);
        ApplyAssemblerBudget(client, PhoneBudget);

        client.mainDialogue = CreatePhoneTradeDialogue(client);
        WorkroomDriver.Current?.LuoxiStory.ApplyDiscount(client);
        return client;
    }

    internal static Dialogue CreatePhoneTradeDialogue(StoreClient client)
    {
        var greeting = new Dialogue().SetText(client.displayName, LanguageText.Get("text.13aa4b2a3621"));
        var offerLine = new Dialogue().SetText(client.displayName, LanguageText.Get("text.a3ec80c70209"));
        greeting.isMainDialog = true;
        greeting.SetNextDialogue(offerLine);
        return greeting;
    }

    internal static void ApplyDeliveryBudget(StoreClient client)
    {
        if (!ServerOrdersRuntime.IsDelivery(client))
            throw new InvalidOperationException("仅预订送货洛夕可使用零预算。");
        client.SetBudget(0);
        client.OverrideBudget(0);
        client.clientCash = 0;

        client.useClientBudget = true;
        client.budgetConversionRate = 1;
    }

    internal static void PrepareDeliveryDialogue(StoreClient client)
    {
        if (!ServerOrdersRuntime.IsDelivery(client))
            throw new InvalidOperationException("仅预订送货洛夕可使用送货对白。");
        var greeting = new Dialogue().SetText(client.displayName,
            LanguageText.Get("serverroom.m2.delivery_stock_failed"));
        greeting.isMainDialog = true;
        client.mainDialogue = greeting;
        client.isMainDialogueStarted = false;
    }

    internal static Dialogue GetCallDialog(StorePhoneClient contact)
    {
        if (contact.phoneState == StorePhoneClient.PhoneState.Cooldown)
            return PhoneDialogList.GenericCooldown(LanguageText.Get("text.e419ca83983b"));
        var greeting = new Dialogue().SetText(LanguageText.Get("text.e419ca83983b"),
            LanguageText.Get("text.8b2de9772e65") );
        var reply = new Dialogue().SetText(LanguageText.Get("text.e419ca83983b"),
            LanguageText.Get("text.8bf853ae1d76") );
        greeting.SetNextDialogue(reply);
        return greeting;
    }

}
