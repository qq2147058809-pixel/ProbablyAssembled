using System;
using System.Collections.Generic;
using System.Globalization;

namespace PCExpansion;

internal static class ComponentItemDefinitions
{
    internal const string SplitBudgetTag = "PCREPAIR_COMPONENT_SPLIT_BUDGET";
    private static readonly ItemAttachment[] wholeBehavior = { new ComponentAttachment(), new SavedSpriteAttachment() };
    private static readonly ItemAttachment[] partBehavior = { new PassiveMaterialAttachment(), new PartPresentationAttachment(), new SavedSpriteAttachment() };
    internal static IEnumerable<ItemDefinition> All()
    {
        foreach (var model in ComponentCatalog.AllItems())
        {
            var spec = model;
            yield return new ItemDefinition(spec.Id, spec.Owner.IsCase ? "machine_bay" : "common_electronic",
                (item, values) =>
                {
                    item.unitCount = 1;
                    ApplyWhole(item, spec.Id);
                    // Only genuine new whole components get a generation-time budget.
                    // Native decoding creates a temporary factory object before applying saved state.
                    if (!ItemSetup.Restoring && spec.Broken && WorkroomComponentTemplates.TryWhole(spec.Id, out _, out _, out _))
                    {
                        item.EnableTag(SplitBudgetTag, false);
                        var intactBudget = spec.Model.Value(false);
                        item.state.GetTag(SplitBudgetTag).SetString(intactBudget
                            .ToString(CultureInfo.InvariantCulture));
                        if (spec.Model.Gpu != null && !spec.Model.IsLegacy)
                            WorkroomComponentParts.SaveFactorySplit(item, spec, intactBudget);
                    }
                }, wholeBehavior,
                spec.Owner.IsCase && spec.Broken ? item => CaseUnboxing.EnsureLootAndLock(item, spec.Tier) : null);
        }
        foreach (var model in WorkroomComponentTemplates.Definitions)
            foreach (var damage in new[] { false, true })
            {
                var definition = model; var broken = damage;
                yield return new ItemDefinition(WorkroomComponentTemplates.ItemId(definition, broken), "common_electronic",
                    (item, values) => InitializePart(item, definition, broken, values), partBehavior, isPart: true);
            }
    }
    private static void InitializePart(GameItem item, WorkroomComponentTemplates.PartDefinition definition, bool broken, PartValues? values)
    {
        var template = definition.Family; var kind = definition.Kind; var tier = definition.Tier;
        var intact = values?.Intact ?? definition.FixedValue ?? WorkroomComponentTemplates.PartValue(template, kind, tier,
            WorkroomComponentTemplates.BaseValue(template, tier));
        var current = values?.Current ?? (broken ? WorkroomComponentParts.BrokenValue(intact) : intact);
        var part = new WorkroomComponentParts.PartInfo
        {
            Version = WorkroomComponentParts.PartVersion, Family = template.Key, Kind = kind, Tier = tier,
            CapacityGB = definition.CapacityGB, Specification = definition.Specification,
            Intact = intact, Current = current, Broken = broken
        };
        var id = WorkroomComponentTemplates.ItemId(definition, broken);
        WorkroomComponentParts.ValidatePart(new WorkroomItemCodec.Node { Identifier = id, Part = part });
        WorkroomComponentParts.WritePart(item, part);
        item.identifier = id;
        item.unitCount = 1;
        WorkroomComponentParts.UpdateText(item, definition, broken, intact);
        item.SetShape(new GridShapeBuilder(kind == "body" ? template.BoardWidth : 1,
            kind == "body" ? template.BoardHeight : 1).SetDataFill(1).Build());
        item.SetSpriteQuick("", item.identifier);
        item.RemoveAllGameItemType(); item.SetGameItemType("MATERIAL"); item.SetGameItemType(ComponentNative.SuppliesType);
        item.EnableTag("PCREPAIR_COMPONENT_PART", false);
        if (template.Key == "gpu") { item.EnableTag("PCREPAIR_GPU_PART", false); item.EnableTag("PCREPAIR_GPU_PART_" + kind.ToUpperInvariant(), false); }
        foreach (var tag in ComponentCatalog.TierTags) item.DisableTag(tag, false);
        if (tier is >= 1 and <= 5) item.EnableTag(ComponentCatalog.TierTags[tier - 1], false);
        if (broken) item.EnableTag(ComponentCatalog.BrokenTag, false); else item.DisableTag(ComponentCatalog.BrokenTag, false);
        item.DisableTag("BROKEN_MACHINE", false);
        AssemblerTrading.RefreshLowerForWorkroom(item);
        item.soundDragStart = "module_drag"; item.soundDragEnd = "module_drop";
    }
    internal static void ApplyWhole(GameItem item, string id)
    {
        var spec = ComponentCatalog.Find(id) ?? throw new InvalidOperationException("配件定义不存在：" + id);
        // Repair or a genuine intact replacement ends the manufactured-broken
        // valuation; later damage must follow its own current state.
        if (!spec.Broken)
        {
            item.DisableTag(ProductionOutput.CaseValueTag, false);
            item.modifiedState?.dict?.Remove(ProductionOutput.CaseValueTag);
        }
        item.identifier = spec.Id;
        item.identifierName = ComponentItemText.Name(spec);
        item.SetName(item.identifierName);
        item.shortDescription = item.longDescription = ComponentItemText.WithDetails(ComponentItemText.Description(spec), spec, null);
        item.flavorText = ComponentItemText.Flavor(spec);
        var value = spec.Value;
        if (spec.Owner.IsCase && spec.Broken)
            value = item.IsTag(CaseUnboxing.SpawnedTagName) && !item.IsTag(CaseUnboxing.LockedTagName)
                ? 0 : CaseEconomy.CratePrice(spec.Tier);
        item.SetValue(value);
        item.SetShape(new GridShapeBuilder(spec.Owner.Width, spec.Owner.Height).SetDataFill(1).Build());
        item.SetSpriteQuick("", spec.Id);
        item.RemoveAllGameItemType(); item.SetGameItemType(spec.Owner.IsCase ? "MACHINE" : "MATERIAL");
        item.SetGameItemType(ComponentNative.SuppliesType);
        item.EnableTag(spec.Owner.Tag, false);
        foreach (var tag in ComponentCatalog.TierTags) item.DisableTag(tag, false);
        item.EnableTag(ComponentCatalog.TierTags[spec.Tier - 1], false);
        if (!spec.Owner.IsCase)
        {
            item.EnableTag(ComponentCatalog.MarkerTag, false);

            item.soundDragStart = "module_drag"; item.soundDragEnd = "module_drop";
        }
        else
        {
            item.EnableTag("MACHINE_TAG", false); item.EnableTag("NESTABLE_DEVICE_TAG", false);
            item.soundContainerOpen = spec.Broken ? "food_can_open" : "open_machine";
            item.soundContainerClose = spec.Broken ? "close_machine_light" : "close_machine";
            item.soundDragStart = "metal_machine_drag"; item.soundDragEnd = "metal_machine_drop";
        }
        if (spec.Broken) item.EnableTag(ComponentCatalog.BrokenTag, false); else item.DisableTag(ComponentCatalog.BrokenTag, false);
        item.DisableTag("BROKEN_MACHINE", false);
        ComponentNative.SetTradeProperties(item, !spec.Owner.IsCase && ComponentCatalog.IsHighEndEligible(spec), !spec.Owner.IsCase && ComponentCatalog.IsHighContrabandEligible(spec));
        if (spec.Owner.IsCase && !spec.Broken) CaseEconomy.EvaluateCase(item);
        else AssemblerTrading.RefreshLowerForWorkroom(item);
        WorkroomMachineAssembly.Refresh(item);
        if (WorkroomComponentTemplates.TryWhole(spec.Id, out var family, out _, out _))
        {
            WorkroomComponentParts.EnsureSeed(item, family.Key);
            WorkroomComponentParts.RefreshComposition(item);
        }
    }

}
