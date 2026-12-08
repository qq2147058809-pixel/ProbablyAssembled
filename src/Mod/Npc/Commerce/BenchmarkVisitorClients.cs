using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Benchmark;
using PCExpansion.Logic.Npc;

namespace PCExpansion;

internal static class BenchmarkVisitorClients
{
    private static readonly Func<StoreClient> LowerFactory = () => CreateRandom(FactionCommerceRules.Lower);
    private static readonly Func<StoreClient> UpperFactory = () => CreateRandom(FactionCommerceRules.Upper);
    private static readonly Func<StoreClient> BlackFactory = () => CreateRandom(FactionCommerceRules.Black);
    internal static bool IsVisitor(StoreClient? client) => client != null &&
        BenchmarkVisitorRules.IsIdentity(Core.Clean(client.identifier));

    internal static void Register()
    {
        FactionCommerce.Register(StoreClientList.generalPool, LowerFactory, nameof(StoreClientList.CreateLowerLevelChemist));
        FactionCommerce.Register(StoreClientList.upperLevelPool, UpperFactory, nameof(StoreClientList.CreateUpperLowerVisitor));
        FactionCommerce.Register(StoreClientList.blackMarketPool, BlackFactory, nameof(StoreClientList.CreateShadyMerchant));
    }

    private static StoreClient CreateRandom(string faction)
    {
        var tier = FactionCommerce.PickTier(faction);
        var black = faction == FactionCommerceRules.Black;
        var workload = !black && ComponentCatalog.AmdEnabled ? RNG.GetRandomInt(0, 3) switch
        { 2 => BenchmarkWorkload.Gaming, 3 => BenchmarkWorkload.Rendering, _ => BenchmarkWorkload.Overall } : BenchmarkWorkload.Overall;
        var variant = RNG.GetRandomInt(0, 3);
        var graphicsModel = ComponentCatalog.AmdEnabled || variant is 2 or 3 ? ComponentCatalog.PickModel(
            ComponentCatalog.All.Single(type => type.Tag == ComponentCatalog.GpuTag),
            tier, count => RNG.GetRandomInt(0, count - 1)) : null;
        var cpu = ComponentCatalog.AmdEnabled ? ComponentCatalog.PickModel(
            ComponentCatalog.All.Single(type => type.Tag == ComponentCatalog.CpuTag), tier, count => RNG.GetRandomInt(0, count - 1)) : null;
        var prototype = BenchmarkDemandPrototype.CreateForModels(tier, graphicsModel, cpu);
        var score = black ? null : ComputerBenchmark.EvaluateNew(prototype);
        if (!black && !score!.Available) throw new InvalidOperationException("跑分访客参考配置不可用。");
        var requirements = new List<HardwareRequirement>();
        foreach (var part in prototype.Hardware)
            if ((part.Kind == "cpu" && (variant == 1 || variant == 3)) ||
                (part.Kind == "gpu" && (variant == 2 || variant == 3)))
                requirements.Add(new HardwareRequirement(part.Kind, HardwareRequirementMode.ExactModel, part.ModelId, part.Tier));
        var demand = new ComputerDemand(Guid.NewGuid().ToString("N"), black ? 0 : BenchmarkVisitorRules.MinimumScore(score!, workload),
            BenchmarkCandidateV1.Version, requirements, (black ? 3000 : 0) + requirements.Count * 1000, faction, tier) { Workload = workload };
        // Full configuration ceiling, negotiation headroom and native upper-tip headroom.
        var ordinaryBudget = checked(WorkroomMachineAssembly.MaximumMachineValue(tier) * 2);
        if (faction == FactionCommerceRules.Upper) ordinaryBudget = checked(ordinaryBudget * 115 / 100);
        if (!CustomerDemandRules.TryPrice(demand, ordinaryBudget, out var budget) || budget <= 0 || budget > int.MaxValue)
            throw new InvalidOperationException("采购访客预算超出原生范围。");
        return Create(BenchmarkVisitorRules.Identity(demand, (int)budget));
    }
    internal static StoreClient Create(string id)
    {
        var demand = BenchmarkVisitorRules.Read(id, out var budget);
        var client = new StoreClient
        {
            identifier = id,
            displayName = demand.Procurement ? LanguageText.Get("npc.procurement.name") :
                demand.Requirements.Count == 0 ? LanguageText.Get("npc.benchmark.name") : LanguageText.Get("npc.benchmark.specialist"),
            spriteName = FactionCommerce.Portrait(demand.Faction),
            clientFaction = demand.Faction,
            clientIntent = StoreClient.ClientIntent.SELLNBUY,
            CanReturn = false, CanReturnAsBuyer = false
        };
        client.displayName = LanguageText.Get("npc.commerce.name", StoreReputation.GetFactionNameByID(demand.Faction), client.displayName);
        client.realName = client.displayName;
        client.SetBudget(budget);
        client.OverrideBudget(budget);
        client.clientCash = budget;
        client.useClientBudget = true;
        Configure(client);
        client.CompleteClientCreation();
        return client;
    }

    internal static void Configure(StoreClient client, bool restoring = false)
    {
        var demand = BenchmarkVisitorRules.Read(Core.Clean(client.identifier), out _);
        if (client.clientFaction != demand.Faction)
            throw new InvalidOperationException("采购客保存的阵营与访问凭据冲突。");
        client.clientBuyingTagList.Clear();
        client.clientBuyingIdList.Clear();
        client.willAcceptItem = item => Allows(client, item);
        client.isMultiBuyDisabled = true;
        client.isRequireVariety = true;
        client.budgetConversionRate = 0;
        client.AddBasicDialog();
        if (restoring)
        {
            var accepted = client.acceptDealDialogue;
            accepted.SetStartAction(() => client.OnDealAccepted(accepted));
        }
        client.placedWrongItemWhenSellingToDialogue = new Dialogue().SetText(client.displayName,
            demand.Procurement ? LanguageText.Get("npc.procurement.refusal") : demand.Workload == BenchmarkWorkload.Overall ?
                LanguageText.Get("npc.benchmark.refusal") : LanguageText.Get("npc.benchmark.special_refusal"));
        if (client.isIntroduced) return;
        var hardware = string.Join(" / ", demand.Requirements.Select(requirement =>
            ComponentItemText.Name(ComponentCatalog.Find(requirement.ModelId)!)));
        string text;
        if (demand.Procurement)
            text = demand.Requirements.Count == 0 ? LanguageText.Get("npc.procurement.simple_greeting") :
                LanguageText.Get("npc.procurement.greeting", hardware, demand.PremiumBasisPoints / 100);
        else
            text = demand.Requirements.Count == 0 ?
                LanguageText.Get("npc.benchmark.simple_greeting", demand.RequiredTier, demand.MinimumScore) :
                LanguageText.Get("npc.benchmark.faction_greeting", demand.RequiredTier, demand.MinimumScore,
                    hardware, demand.PremiumBasisPoints / 100);
        if (demand.Workload != BenchmarkWorkload.Overall)
            text = LanguageText.Get("npc.benchmark.workload_order", demand.RequiredTier,
                demand.Workload == BenchmarkWorkload.Gaming ? LanguageText.Argument("benchmark.gaming") : LanguageText.Argument("benchmark.rendering"),
                demand.MinimumScore, hardware, demand.PremiumBasisPoints / 100);
        var greeting = new Dialogue().SetText(client.displayName, text);
        greeting.isMainDialog = true;
        NpcCommerceRuntime.BindIntroduction(client, greeting, greeting, static (_, visitor) => visitor.OnIntroduced());
        client.mainDialogue = greeting;
        client.isMainDialogueStarted = false;
    }

    // Quote eligibility intentionally ignores the receipt: native SellItem records variety BEFORE pricing.
    internal static bool Matches(StoreClient client, GameItem? item)
    {
        if (item == null || item.unitCount != 1 || !ComputerCase.IsCase(item) ||
            item.IsTag("NOT_FOR_RESALE") || item.IsTag(ComponentCatalog.BrokenTag) || item.IsTag("BROKEN_MACHINE")) return false;
        var demand = BenchmarkVisitorRules.Read(Core.Clean(client.identifier), out _);
        var facts = WorkroomMachineFacts.Read(item);
        return facts != null &&
            facts.Complete && !facts.BodyBroken && facts.ConfigurationTier == demand.RequiredTier &&
            facts.Parts.All(part => !part.Broken) &&
            CustomerDemandRules.AcceptsReport(demand, facts.Benchmark) == DemandRefusal.None;
    }

    internal static bool Allows(StoreClient client, GameItem? item) =>
        client.varietyTrackingList.Count == 0 && Matches(client, item);

    internal static void Restore(PlayerStore store)
    {
        var stack = store.storeClientManager?.clientStack;
        if (stack != null)
            foreach (var queued in stack)
                if (IsVisitor(queued)) Configure(queued, restoring: true);
        var client = store.currentClientInstance?.GetClientBlueprint();
        if (IsVisitor(client)) Configure(client!, restoring: true);
        // Existing budget and native variety receipt survive restore unchanged.
    }
}
