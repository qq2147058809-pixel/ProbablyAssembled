namespace PCExpansion;

internal sealed partial class MarketQuoteRuntime
{
    private static bool IsDirectedModel(ComponentCatalog.Item? spec) =>
        spec is { Broken: false } && ServerOrderCatalog.IsDirected(spec.Owner.Stem, spec.Tier);

    internal static long StandardOrderProcurementQuote(ComponentCatalog.Item spec, long contrabandHighPercent, bool luoxiDiscount)
    {
        var market = ComponentCatalog.IsHighEndEligible(spec) ? HighEndPricing.MarkupPercent : 0L;
        if (ComponentCatalog.IsHighContrabandEligible(spec)) market += contrabandHighPercent;
        if (luoxiDiscount) market -= 10;
        // The catalog uses the intact standard structure, including the GPU's
        // full standard VRAM. Live offers still quote their actual composition.
        var basis = ProcurementPricing.WholeBase(spec.Owner.Stem, spec.Tier, spec.Value, spec.Broken);
        return ProcurementPricing.Quote(basis, market, directed: IsDirectedModel(spec));
    }


    private bool IsProcurement(GameItem item)
    {
        if (!driver.Enabled || GeneralHelper.IsItemOwned(item) ||
            item.IsTag(WorkroomMachineAssembly.Tag) || item.IsTag(CaseUnboxing.LockedTagName) ||
            item.IsTag(WorkroomCrateContents.Tag)) return false;
        var id = Core.Clean(item.identifier);
        if (ComponentCatalog.Find(id) == null && !WorkroomComponentTemplates.TryPart(id, out _, out _, out _)) return false;
        var client = NativeGameAccess.ExistingStore?.currentClientInstance?.GetClientBlueprint();
        return AssemblerClients.IsLowerAssembler(client) && item.IsTag(AssemblerClients.LowerStockTag) ||
            AssemblerClients.IsPhoneAssembler(client) && (item.IsTag(AssemblerClients.PhoneStockTag) || item.IsTag(ServerOrdersRuntime.StockTag)) ||
            NpcSupplier.IsSupplier(client) && item.IsTag(NpcSupplier.StockTag) ||
            RepairVisitorClients.IsVisitor(client) && item.IsTag(RepairVisitorClients.StockTag) ||
            UpperBuyerClients.IsBuyer(client) && item.IsTag(UpperBuyerClients.StockTag);
    }

    private bool TryComposeProcurement(GameItem item, double finalFactor, out long value)
    {
        value = 0;
        if (!IsProcurement(item)) return false;
        var spec = ComponentCatalog.Find(Core.Clean(item.identifier));
        decimal basis;
        if (item.IsTag(WorkroomComponentParts.CompositionTag))
            basis = CompositionValue(item)!.ProcurementValue;
        else if (WorkroomComponentTemplates.TryPart(Core.Clean(item.identifier), out var family, out var kind, out var tier))
        {
            var part = WorkroomComponentParts.ReadPart(item)!;
            basis = ProcurementPricing.UnitBase(family.Key, kind, tier, part.Specification, part.Intact, part.Broken);
            if (!part.Broken) basis *= 1.10m;
        }
        else
        {
            basis = ProcurementPricing.WholeBase(spec!.Owner.Stem, spec.Tier,
                HardwareEconomyPrices.Component(spec.Owner.Stem, spec.Tier), spec.Broken);
        }
        // Contraband status belongs to the root tags. Its native price feature
        // may not yet exist (or may be skipped by a permit); never use that
        // presentation feature as a second source of the intrinsic premium.
        var store = NativeGameAccess.ExistingStore!;
        long market = ContrabandHelper.GetContrabandLevelInInt(item) switch
        {
            1 => store.contrabandMarkupLow,
            2 => store.contrabandMarkupMid,
            3 => store.contrabandMarkupHigh,
            4 => store.contrabandMarkupCritial,
            _ => 0
        };
        foreach (var feature in item.itemFeatures)
        {
            if (feature.isDisabled || feature.category == "contrabandMarkUp" ||
                feature.GetValueStage() != ItemFeature.ValueStage.Market) continue;
            if (feature.identifier == HighEndPricing.FeatureId ||
                feature.featureType == ItemFeature.FeatureType.TemporaryBuying)
                market += feature.GetCurrentValueMod();
        }
        var directed = IsDirectedModel(spec) && item.unitCount == 1 && !item.IsTag(ComponentCatalog.BrokenTag) &&
            item.IsTag(ServerOrdersRuntime.StockTag) && item.IsTag(ServerOrdersRuntime.BPricingStockTag) &&
            ServerOrdersRuntime.IsDelivery(store.currentClientInstance?.GetClientBlueprint());
        value = ProcurementPricing.Quote(basis, market, finalFactor, directed);
        return true;
    }
}
