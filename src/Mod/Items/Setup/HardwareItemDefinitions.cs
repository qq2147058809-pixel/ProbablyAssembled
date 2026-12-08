using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

internal static class HardwareItemDefinitions
{
    private static readonly ItemAttachment[] behavior = { new MachineContainerAttachment(), new SavedSpriteAttachment() };
    private static readonly ItemAttachment[] coprocessorBehavior = { new PassiveMaterialAttachment(), new SavedSpriteAttachment() };

    internal static IEnumerable<ItemDefinition> All()
    {
        foreach (var definition in ServerRoomMachine.Definitions.Append(ServerRoomMachine.Production))
            yield return new ItemDefinition(definition.Identifier, "machine_bay", (item, _) => Initialize(item, definition), behavior);
        yield return new ItemDefinition(ServerRoomMiningModel.ArrayCoprocessor, "common_electronic",
            (item, _) => InitializeCoprocessor(item), coprocessorBehavior);
    }
    private static void Initialize(GameItem item, ServerRoomMachine.Definition definition)
    {
        var name = ServerRoomHardware.Name(definition);
        var description = SpecialHardwareText.DedicatedDescription(definition);
        item.identifier = definition.Identifier;
        item.identifierName = name;
        item.SetName(name);
        item.shortDescription = description;
        item.longDescription = description;
        item.flavorText = HardwareCopy.SpecialFlavor(definition.Identifier);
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

    internal static string CoprocessorName() => LanguageText.Get("serverroom.item.array_coprocessor");

    private static void InitializeCoprocessor(GameItem item)
    {
        item.identifier = ServerRoomMiningModel.ArrayCoprocessor;
        item.identifierName = CoprocessorName();
        item.SetName(item.identifierName);
        item.shortDescription = item.longDescription = SpecialHardwareText.ArrayDescription();
        item.flavorText = "";
        item.unitCount = 1;
        item.SetValue(8000);
        item.SetShape(new GridShapeBuilder(2, 4).SetDataFill(1).Build());
        item.SetSpriteQuick("", item.identifier);
        item.RemoveAllGameItemType();
        item.DisableTag("MATERIAL_TAG", false);
        item.SetGameItemType(ComponentNative.SuppliesType);
        item.soundDragStart = "module_drag";
        item.soundDragEnd = "module_drop";
    }
}