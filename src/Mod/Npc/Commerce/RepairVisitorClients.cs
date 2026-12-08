using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Npc;

namespace PCExpansion;

internal static class RepairVisitorClients
{
    internal const string PurchasedTag = "PCREPAIR_REPAIR_VISITOR_PURCHASE_COMPLETE";
    internal const string StockTag = "PCREPAIR_REPAIR_VISITOR_STOCK";
    private static readonly Func<StoreClient> LowerFactory = () => CreateRandom(FactionCommerceRules.Lower);
    private static readonly Func<StoreClient> UpperFactory = () => CreateRandom(FactionCommerceRules.Upper);
    internal static bool IsVisitor(StoreClient? client) => client != null &&
        RepairVisitorRules.IsIdentity(Core.Clean(client.identifier));

    internal static void Register()
    {
        FactionCommerce.Register(StoreClientList.generalPool, LowerFactory, nameof(StoreClientList.CreateLowerLevelChemist));
        FactionCommerce.Register(StoreClientList.upperLevelPool, UpperFactory, nameof(StoreClientList.CreateUpperLowerVisitor));
    }

    internal static bool IsNewCandidate(ComponentCatalog.Item item) => item.Broken && !item.Owner.IsCase &&
        item.Owner.Tag != ComponentCatalog.CpuTag &&
        (item.Owner.Tag != ComponentCatalog.MotherboardTag || item.Tier <= 3);

    private static StoreClient CreateRandom(string faction)
    {
        var tier = FactionCommerce.PickTier(faction);
        var categories = ComponentCatalog.AllItems().Where(item => item.Tier == tier && item.Model.IsLegacy && IsNewCandidate(item)).ToArray();
        var category = categories[RNG.GetRandomInt(0, categories.Length - 1)].Owner;
        var model = ComponentCatalog.PickModel(category, tier, count => RNG.GetRandomInt(0, count - 1));
        return Create(RepairVisitorRules.IdentityForFaction(new ComponentCatalog.Item(model, true), faction));
    }
    internal static StoreClient Create(string identifier)
    {
        var broken = RepairVisitorRules.Read(identifier, out var budget);
        var faction = RepairVisitorRules.Faction(identifier);
        var client = new StoreClient
        {
            identifier = identifier,
            displayName = LanguageText.Get("npc.repair_visitor.name"),
            spriteName = FactionCommerce.Portrait(faction),
            clientFaction = faction,
            clientIntent = StoreClient.ClientIntent.SELLNBUY,
            isMultiBuyDisabled = true,
            isRequireVariety = true,
            CanReturn = false,
            CanReturnAsBuyer = false,
            budgetConversionRate = 0
        };
        client.displayName = LanguageText.Get("npc.commerce.name", StoreReputation.GetFactionNameByID(client.clientFaction), client.displayName);
        client.realName = client.displayName;
        client.SetBudget(budget);
        client.OverrideBudget(budget);
        client.clientCash = budget;
        client.useClientBudget = true;
        Configure(client, broken);
        client.CompleteClientCreation();
        return client;
    }

    internal static void Configure(StoreClient client, ComponentCatalog.Item? broken = null)
    {
        var restoring = broken == null;
        broken ??= RepairVisitorRules.Read(Core.Clean(client.identifier), out _);
        if (client.clientFaction != RepairVisitorRules.Faction(Core.Clean(client.identifier)))
            throw new InvalidOperationException("维修客保存的阵营与访问凭据冲突。");
        client.clientBuyingTagList.Clear();
        client.clientBuyingIdList.Clear();
        // Native ID/tag shortcuts must never bypass actual condition/configuration checks.
        client.willAcceptItem = item => Allows(client, item);
        client.isMultiBuyDisabled = true;
        client.isRequireVariety = true;
        client.budgetConversionRate = 0;
        client.AddBasicDialog();
        // CompleteClientCreation wires this for a fresh factory. Restore must rebind the
        // replacement basic dialogue without repeating all native creation callbacks.
        if (restoring)
        {
            var accepted = client.acceptDealDialogue;
            accepted.SetStartAction(() => client.OnDealAccepted(accepted));
        }
        client.placedWrongItemWhenSellingToDialogue = new Dialogue().SetText(client.displayName,
            LanguageText.Get("npc.repair_visitor.refusal"));
        if (client.isIntroduced) return;
        var intact = new ComponentCatalog.Item(broken.Model, false);
        var greeting = new Dialogue().SetText(client.displayName,
            LanguageText.Get("npc.repair_visitor.greeting", ComponentItemText.Name(intact)));
        greeting.isMainDialog = true;
        NpcCommerceRuntime.BindIntroduction(client, greeting, greeting,
            static (runtime, visitor) =>
            {
                Stock(runtime, PlayerStore.Instance, visitor);
                visitor.OnIntroduced();
            });
        client.mainDialogue = greeting;
        client.isMainDialogueStarted = false;
    }

    internal static bool Allows(StoreClient client, GameItem? item)
    {
        if (item == null || !IsVisitor(client) || client.IsTag(PurchasedTag)) return false;
        var broken = RepairVisitorRules.Read(Core.Clean(client.identifier), out _);
        var id = Core.Clean(item.identifier);
        var target = broken.Model.IntactId;
        if (id != target || item.unitCount != 1 || !ComponentNative.IsComponent(item) ||
            item.IsTag(ComponentCatalog.BrokenTag) || item.IsTag("BROKEN_MACHINE") ||
            item.IsTag("NOT_FOR_RESALE") || client.IsItemInVarietyList(item)) return false;
        var composition = WorkroomComponentParts.ReadComposition(item);
        if (composition != null && broken.Model.Gpu is { } gpu &&
            !composition.Any(part => part.Identifier == gpu.CoreId)) return false;
        var damaged = composition != null && composition.Any(part => part.Broken);
        var tier = composition == null ? ComponentNative.TierOf(item) : WorkroomComponentParts.EffectiveTier(composition);
        if (broken.Owner.Tag == ComponentCatalog.MotherboardTag)
        {
            var board = WorkroomMachineAssembly.Read(item);
            if (!WorkroomMachineAssembly.AllowsBoardPurchase(board, broken.Tier, damaged,
                broken.Tier, broken.Tier)) return false;
        }
        return RepairVisitorRules.Matches(broken, id, item.unitCount, damaged, tier, false);
    }

    internal static void Stock(NpcCommerceRuntime runtime, PlayerStore store, StoreClient client)
    {
        var broken = RepairVisitorRules.Read(Core.Clean(client.identifier), out _);
        if (client.isIntroduced && !client.IsTag("PCREPAIR_NPC_OFFER_REPAIR_VISITOR_READY") &&
            !client.IsTag("PCREPAIR_NPC_OFFER_REPAIR_VISITOR_DONE"))
            throw new InvalidOperationException("已介绍维修客缺少原供货记录，停止补货。");
        runtime.Stock(store, client, StockTag, "REPAIR_VISITOR",
            () => new List<string> { broken.Id }, 1, 1, id => id == broken.Id);
    }

    internal static void Restore(NpcCommerceRuntime runtime, PlayerStore store)
    {
        var stack = store.storeClientManager?.clientStack;
        if (stack != null)
            foreach (var queued in stack)
                if (IsVisitor(queued)) Configure(queued);
        var client = store.currentClientInstance?.GetClientBlueprint();
        if (!IsVisitor(client)) return;
        Configure(client!); // Never reset remaining budget or variety/offer receipts on restore.
        if (store.isClientArrived) Stock(runtime, store, client!);
    }
}
