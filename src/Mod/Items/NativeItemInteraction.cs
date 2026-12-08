using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using PCExpansion.FormalR02;
using UnityEngine;

namespace PCExpansion;

// Same recipe inputs and native routing protection as the established mechanic.
internal static class ComponentRepair
{
    private static readonly string[] materials = { "common_electronic", "metal_ingot", "nuts_metal", "printer_plastic", "scrap_metal", "wire" };
    private static readonly HashSet<string> targeting = new(materials, StringComparer.Ordinal) { "energy_credit" };
    internal static string[] GetRepairMaterialIds() => (string[])materials.Clone();
    private static bool Blocks(GameItem? source, GameItem? target) => (NativeSaveHooks.Active?.Enabled == true) &&
        source != null && target != null && targeting.Contains(Core.Clean(source.identifier)) &&
        ComponentCatalog.Find(Core.Clean(target.identifier)) is { Broken: true };

    [HarmonyPatch(typeof(ItemBehaviourManager), nameof(ItemBehaviourManager.Target))]
    private static class Behaviour
    { private static bool Prefix(GameItem __0, GameItem __1) => !Blocks(__0, __1); }

    [HarmonyPatch]
    private static class Eligibility
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (var name in new[] { "MayTarget", "CanTarget" })
                yield return AccessTools.DeclaredMethod(typeof(GameItem), name, new[] { typeof(GameItem) })
                    ?? throw new MissingMethodException(typeof(GameItem).FullName, name);
        }
        private static bool Prefix(GameItem __instance, GameItem __0, ref bool __result)
        { if (!Blocks(__instance, __0)) return true; __result = false; return false; }
    }

    [HarmonyPatch(typeof(GameItem), nameof(GameItem.Target))]
    private static class Target
    { private static bool Prefix(GameItem __instance, GameItem __0) => !Blocks(__instance, __0); }
}

// Assembly and repair belong to the workroom. Native click actions also run
// with the single-click options enabled, so guard their shared ClickAction.
internal static class ComputerItemInteraction
{
    internal static bool IsBody(GameItem item) => ComputerCase.IsCase(item)
        || ServerRoomHardware.IsHardware(item);

    internal static bool Intercept(GameItem item)
    {
        if (!(NativeSaveHooks.Active?.Enabled == true) || item == null) return true;
        // Cards expose their information in tooltips; their inherited handnote panel is blank.
        if (NpcItemDefinitions.IsContactCard(item) || MysteriousContactCard.IsCard(item)) return false;
        if (CollectionHardwareProfiles.TryComponent(Core.Clean(item.identifier), out _)) return false;
        if (IsBody(item)) return HasNativeContents(item);
        return !ComponentNative.IsComponent(item) && !item.IsTag("PCREPAIR_COMPONENT_PART");
    }

    internal static bool HasNativeContents(GameItem item)
    {
        // Earlier versions exposed the inherited machine-bay inventory.
        // Preserve both its take-out window and opening hint until emptied.
        // ConfigureContainer forbids further deposits.
        if (item.contentWindow is { } window)
            foreach (var node in window.children)
                if (node is GameInventory inventory && inventory.childItems.Count != 0) return true;
        return false;
    }

    internal static void ConfigureContainer(GameItem item)
    {
        // MachineBay installs exactly these two callbacks. They call
        // SetSpriteAndShape("Items/items_tool2", "machine_bay" + count).
        // Keep the actual graph and removal path, including earlier contents.
        foreach (var node in item.contentWindow.children)
            if (node is GameInventory inventory)
            {
                inventory.mayInventoryAddItemFunc = (_, _) => false;
                inventory.onSlotAddItemEndFunc = null;
                inventory.onSlotRemoveItemEndFunc = null;
            }
    }

}

[HarmonyPatch]
internal static class ComputerItemOpenPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        foreach (var name in new[] { "DoubleClickAction", "OpenContentAction", "OpenExamineAction", "ClickAction" })
            yield return ModReflect.Target(typeof(ItemMouseDoubleClickHandler), name,
                name == "ClickAction" ? new[] { typeof(GameItem), typeof(Vector2), typeof(bool), typeof(bool) }
                    : new[] { typeof(GameItem), typeof(Vector2) })
                ?? throw new MissingMethodException(typeof(ItemMouseDoubleClickHandler).FullName, name);
    }
    private static bool Prefix(GameItem __0) => ComputerItemInteraction.Intercept(__0);
}

[HarmonyPatch(typeof(ContainerHelper), nameof(ContainerHelper.IsNestableDevice))]
internal static class CaseNestableGuardPatch
{
    private static void Postfix(GameItem item, ref bool __result)
    {
        if ((NativeSaveHooks.Active?.Enabled == true) && __result && ComputerItemInteraction.IsBody(item)) __result = false;
    }
}

[HarmonyPatch(typeof(ContainerHelper), nameof(ContainerHelper.CreateContainerTooltip),
    new[] { typeof(RichTextBuilder), typeof(GameItem) })]
internal static class ComputerItemContainerTooltipPatch
{
    private static bool Prefix(GameItem item) => !(NativeSaveHooks.Active?.Enabled == true) ||
        !ComputerItemInteraction.IsBody(item) || ComputerItemInteraction.HasNativeContents(item);
}

internal static class NativeItemInteraction
{
    internal static string NormalizeName(string identifier, string name) =>
        identifier == ServerRoomMiningModel.ArrayCoprocessor ? HardwareItemDefinitions.CoprocessorName() :
        identifier == ServerRoomMachineCatalog.DoctorProduction ? ServerRoomHardware.ProductionName() :
        identifier == ProductionCycleMachine.ScannerId && name is ("小件扫描机" or "Component scanner" or "Сканер компонентов")
            ? LanguageText.Get("production.component_scanner.name") :
        !LanguageText.IsChinese || string.IsNullOrEmpty(name) || ComponentCatalog.Find(identifier) == null
            ? name : ItemInformationPresentation.NormalizeComponentName(name);

    internal static CollectionCatalog.Definition? ProjectedCollection(string id)
    {
        if (!id.StartsWith(CollectionProgress.Prefix, StringComparison.Ordinal)) return null;
        var definition = CollectionCatalog.Find(id);
        return definition != null && SpecialHardwareText.IsHardwareCollection(definition) ? definition : null;
    }

    internal static string? SpecialTitle(string id)
    {
        if (id == ServerRoomMiningModel.ArrayCoprocessor) return HardwareItemDefinitions.CoprocessorName();
        // Assembly assigns the same catalog title to dedicated machines, including the Doctor body.
        if (ServerRoomMachine.TryDefinition(id, out var machine)) return ServerRoomHardware.Name(machine);
        if (ProductionCatalog.IsDieSupply(id)) return ProductionSupplyItems.Name(id);
        var collection = ProjectedCollection(id);
        return collection == null ? null :
            LanguageText.Get("collection." + collection.TypeId.Substring(CollectionProgress.Prefix.Length) + ".name");
    }

    internal static bool HasHardwarePresentation(string id) =>
        id.StartsWith("pcrepair.", StringComparison.Ordinal) &&
        (ComponentCatalog.Find(id) != null || WorkroomComponentTemplates.TryPart(id, out _, out _, out _) ||
         id == ServerRoomMiningModel.ArrayCoprocessor || ServerRoomMachine.TryDefinition(id, out _) ||
         ProductionCatalog.IsDieSupply(id) || ProjectedCollection(id) != null);

    internal static string NameForCapture(GameItem item)
    {
        if (HasHardwarePresentation(Core.Clean(item.identifier)))
            return string.IsNullOrEmpty(item.name) ? item.identifier : item.name;
        return item.GetDisplayName();
    }

    internal static string PresentName(GameItem item, bool preferCustomName, string savedName)
    {
        var id = Core.Clean(item.identifier);
        if (!id.StartsWith("pcrepair.", StringComparison.Ordinal) ||
            preferCustomName && GeneralHelper.HasCustomName(item)) return savedName;
        if (ComponentCatalog.Find(id) is { } whole)
        {
            var tag = WorkroomComponentParts.ClaimTag;
            string? claim = null;
            if (item.IsTag(tag))
                claim = item.state.dict.TryGetValue(tag, out var saved) ? saved.valueString : item.GetTagReadonly(tag).valueString;
            var manual = ComponentItemText.ManualTitle(claim);
            if (manual != null) return manual;
            var capacity = ComponentItemText.HasCapacityTitle(whole) ? ComponentItemText.NativeMemoryText(item, whole).Capacity : 0;
            return ComponentItemText.WholeTitle(whole, capacity, item.IsTag(WorkroomMachineAssembly.Tag));
        }
        if (WorkroomComponentTemplates.TryPart(id, out _, out _, out _))
            return WorkroomComponentParts.PartName(WorkroomComponentTemplates.Definition(id), id.EndsWith("_broken", StringComparison.Ordinal));
        return SpecialTitle(id) ?? NormalizeName(id, savedName);
    }

    [HarmonyPatch(typeof(GameItem), nameof(GameItem.GetDisplayName), new[] { typeof(bool) })]
    private static class DisplayName
    {
        private static void Postfix(GameItem __instance, bool __0, ref string __result)
        {
            if (NativeSaveHooks.Active?.Enabled == true)
                __result = PresentName(__instance, __0, __result);
        }
    }
    [HarmonyPatch(typeof(TypeHelper), nameof(TypeHelper.GetTypeDisplayName), new[] { typeof(System.String) })]
    internal static class ShowcaseNamePatch
    {
        private static bool Prefix(string __0, ref string __result)
        {
            if (Core.Clean(__0) != NpcItemDefinitions.ComputerSignShowcaseType) return true;
            __result = LanguageText.Get("text.1ec95543c328");
            return false;
        }
    }

    [HarmonyPatch(typeof(TypeHelper), nameof(TypeHelper.GetTypeColor), new[] { typeof(System.String) })]
    internal static class ShowcaseColorPatch
    {
        private static bool Prefix(string __0, ref UnityEngine.Color __result)
        {
            if (Core.Clean(__0) != NpcItemDefinitions.ComputerSignShowcaseType) return true;
            __result = new UnityEngine.Color(0.34f, 0.65f, 0.34f, 1f);
            return false;
        }
    }
}
