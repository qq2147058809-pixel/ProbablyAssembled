using System;
using System.Linq;

namespace PCExpansion;

internal static class ProcurementVisitors
{
    internal const string FactoryId = "pcrepair.factory_procurement", EnterpriseId = "pcrepair.enterprise_procurement";
    internal static ProductionContractChannel? Channel(StoreClient? client) => client?.identifier switch
    { FactoryId => ProductionContractChannel.Factory, EnterpriseId => ProductionContractChannel.Enterprise, _ => null };
    internal static bool IsBuyer(StoreClient? client) => Channel(client) != null;
    internal static void EnsureRegistered()
    { StoreClientListDict.storeClientDict[FactoryId] = () => Create(ProductionContractChannel.Factory);
        StoreClientListDict.storeClientDict[EnterpriseId] = () => Create(ProductionContractChannel.Enterprise); }
    internal static StoreClient Create(ProductionContractChannel channel)
    {
        var client = StoreClientList.CreateScavGeneral();
        client.spriteName = SpriteDict.GetRandomUpperSpriteName();
        client.clientFaction = StoreClient.FACTION_UPPER;
        client.identifier = channel == ProductionContractChannel.Factory ? FactoryId : EnterpriseId;
        client.displayName = channel == ProductionContractChannel.Factory ? LanguageText.Get("production.procurement.factory_name") : LanguageText.Get("production.procurement.enterprise_name");
        client.realName = client.displayName; client.clientIntent = StoreClient.ClientIntent.BUY;
        client.isOfferWholesale = false; client.isRequireVariety = false; client.isMultiBuyDisabled = false;
        client.AddBasicDialog(); client.isIntroduced = false;
        client.mainDialogue = new Dialogue().SetText(client.displayName, LanguageText.Get("production.procurement.unavailable"));
        client.mainDialogue.isMainDialog = true; client.isMainDialogueStarted = false;
        client.willAcceptItem = _ => false;
        return client;
    }
    internal static void Configure(StoreClient client, ProcurementRuntime runtime, ProcurementDocument.Company company, ServerOrderContext context)
    {
        var contract = company.Contract; var visit = company.VisitId;
        client.willAcceptItem = item => runtime.Allows(client, item);
        if (company.VisitKind == "delivery" && contract != null)
        {
            var budgetTag = "PCREPAIR_PROCUREMENT_BUDGET_" + visit;
            // Actual native payments may include price modifiers for any goods.
            // Refresh tagged visits too; the contract quantity, not a fixed-price
            // cash budget, limits delivery. Native sales still debit this budget.
            client.useClientBudget = true; client.budgetConversionRate = 0;
            client.OverrideBudget(int.MaxValue); client.clientCash = int.MaxValue; client.AddTag(budgetTag);
            var trade = new Dialogue().SetText(client.displayName, LanguageText.Get(contract.Offer.Spec.Kind == ProductionContractKind.Computer ? "production.procurement.delivery_computer" : "production.procurement.delivery",
                Description(contract.Offer.Spec), contract.Offer.Quantity - contract.Delivered, contract.Offer.UnitPrice, contract.Offer.Bonus));
            trade.isMainDialog = true;
            NpcCommerceRuntime.BindIntroduction(client, trade, trade, static (_, visitor) => visitor.OnIntroduced());
            client.mainDialogue = trade; client.isMainDialogueStarted = false;
            return;
        }
        var offered = contract?.Status == "offered";
        var greeting = new Dialogue().SetText(client.displayName, offered
            ? LanguageText.Get("production.procurement.greeting") : LanguageText.Get("production.procurement.no_offer"));
        greeting.isMainDialog = true;
        if (offered)
        {
            client.clientIntent = StoreClient.ClientIntent.SELL;
            NpcCommerceRuntime.BindIntroduction(client, greeting, greeting, (_, visitor) =>
            {
                var order = contract!;
                var tag = NoteTag + order.Id;
                if (!visitor.IsTag(tag))
                {
                    var o = order.Offer;
                    var body = LanguageText.Get(o.Spec.Kind == ProductionContractKind.Computer ? "production.procurement.offer_computer" : "production.procurement.offer", Description(o.Spec), o.Quantity,
                        o.UnitPrice, o.Bonus, o.DueDay);
                    var note = PreBuiltItemHelper.CreateHandnote(body, LanguageText.Get("production.procurement.note"), visitor.displayName, 1);
                    note.EnableTag(tag, false);
                    note.EnableTag(PresentationTag, false);
                    ApplyNoteText(note);
                    if (!context.Owner.TryAddDirectSellingItemToTable(note, false, false, true, 0))
                    {
                        WorkroomDriver.Current?.Storage.NotifyText(LanguageText.Get("production.procurement.no_space"));
                        return;
                    }
                    visitor.AddTag(tag);
                }
                visitor.OnIntroduced();
            });
        }
        else greeting.SetEndAction((Action)(() => runtime.FinishDialogue(client, context, visit)));
        client.mainDialogue = greeting; client.isMainDialogueStarted = false;
    }
    internal const string NoteTag = "PCREPAIR_PROCUREMENT_NOTE_";
    internal const string PresentationTag = "PCREPAIR_PURCHASE_ORDER";
    internal static void ApplyNoteText(GameItem item)
    {
        if (!item.IsTag(PresentationTag)) return;
        item.identifierName = LanguageText.Get("production.procurement.note");
        item.SetName(item.identifierName);
        item.shortDescription = item.longDescription = LanguageText.Get("production.procurement.note_desc");
        item.flavorText = "";
    }
    internal const int NotePrice = 20;
    private static string OutputName(string id) => WorkroomComponentTemplates.TryPart(id, out _, out _, out _)
        ? WorkroomComponentParts.PartName(WorkroomComponentTemplates.Definition(id))
        : ComponentItemText.Name(ComponentCatalog.Find(id) ?? throw new InvalidOperationException("采购产物未知。"));
    private static string FamilyName(string family) => family switch
    { "case" => LanguageText.Get("item.type.computer_case.name"),
      "cpu" => LanguageText.Get("item.type.component_cpu.name"),
      "motherboard" => LanguageText.Get("item.type.component_motherboard.name"),
      _ => WorkroomComponentTemplates.All.Single(item => item.Key == family).Name };
    internal static string Description(ProductionContractSpec spec)
    {
        if (spec.Kind == ProductionContractKind.Part) return LanguageText.Get("production.procurement.spec_part", OutputName(spec.RecipeId));
        if (spec.Kind == ProductionContractKind.Computer) return spec.GpuTier > 0 ? LanguageText.Get("production.procurement.spec_graphics",
            spec.CpuTier, spec.MinimumRamGB, spec.MinimumStorageGB, spec.GpuTier, spec.MinimumVramGB) :
            LanguageText.Get("production.procurement.spec_computer", spec.CpuTier, spec.MinimumRamGB, spec.MinimumStorageGB);
        var result = LanguageText.Get("production.procurement.spec_whole", FamilyName(spec.Family), spec.Tier);
        if (spec.MinimumRamGB > 0) result += " " + LanguageText.Get("production.procurement.minimum_ram", spec.MinimumRamGB);
        if (spec.MinimumStorageGB > 0) result += " " + LanguageText.Get("production.procurement.minimum_storage", spec.MinimumStorageGB);
        if (spec.MinimumVramGB > 0) result += " " + LanguageText.Get("production.procurement.minimum_vram", spec.MinimumVramGB);
        return result;
    }
}
