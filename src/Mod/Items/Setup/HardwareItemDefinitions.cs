using System.Collections.Generic;

namespace PCExpansion;

internal static class HardwareItemDefinitions
{
    private static readonly ItemAttachment[] behavior = { new MachineContainerAttachment(), new SavedSpriteAttachment() };
    internal static IEnumerable<ItemDefinition> All()
    {
        // Only the ten ordinary dedicated bodies. Doctor bodies belong to CollectionItemDefinitions.
        foreach (var model in ServerRoomMachine.Definitions)
        {
            var definition = model;
            yield return new ItemDefinition(definition.Identifier, "machine_bay", (item, _) => Initialize(item, definition), behavior);
        }
    }
    private static void Initialize(GameItem item, ServerRoomMachine.Definition definition)
    {
        var name = LanguageText.Get(definition.Kind == ServerRoomMachine.Mining ?
            "serverroom.item.mining" : "serverroom.item.server", definition.Tier);
        var description = LanguageText.Get(definition.Kind == ServerRoomMachine.Mining ?
            "serverroom.item.mining_description" : "serverroom.item.server_description", definition.Tier);
        item.identifier = definition.Identifier;
        item.identifierName = name;
        item.SetName(name);
        item.shortDescription = description;
        item.longDescription = description;
        item.flavorText = LanguageText.Get("serverroom.item.flavor");
        item.unitCount = 1;
        item.SetValue(definition.BaseValue);
        item.SetShape(new GridShapeBuilder(ServerRoomHardware.GridWidth, ServerRoomHardware.GridHeight).SetDataFill(1).Build());
        item.SetSpriteQuick("", definition.Identifier);
        item.RemoveAllGameItemType();
        item.SetGameItemType("MACHINE");
        item.SetGameItemType("PCREPAIR_COMPUTER_SUPPLIES");
        item.EnableTag("MACHINE_TAG", false);
        item.DisableTag("NESTABLE_DEVICE_TAG", false);
        item.DisableTag(ComponentCatalog.CaseTag, false);
        item.DisableTag(ComponentCatalog.MarkerTag, false);
        item.DisableTag("BROKEN_MACHINE", false);
        item.EnableTag(ServerRoomHardware.MarkerTag, false);
        item.EnableTag(definition.Kind == ServerRoomMachine.Mining ? "PCEXPANSION_MINING_BODY" : "PCEXPANSION_SERVER_BODY", false);
        item.DisableTag(definition.Kind == ServerRoomMachine.Mining ? "PCEXPANSION_SERVER_BODY" : "PCEXPANSION_MINING_BODY", false);
        foreach (var tag in ComponentCatalog.TierTags) item.DisableTag(tag, false);
        item.EnableTag(ComponentCatalog.TierTags[definition.Tier - 1], false);
        item.soundContainerOpen = "open_machine";
        item.soundContainerClose = "close_machine";
        item.soundDragStart = "metal_machine_drag";
        item.soundDragEnd = "metal_machine_drop";
        ComponentNative.SetTradeProperties(item, false, false);
        item.RemoveItemFeatureByID(CaseEconomy.MachinePriceFeatureId);
        WorkroomMachineAssembly.Refresh(item);
        AssemblerTrading.RefreshPurchaseEligibility(item);
    }


}