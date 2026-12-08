using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

/// <summary>Native physical shell, module bay and one-click power boundary for batch servicing.</summary>
internal static class BatchServiceMachine
{
    internal const string Id = "pcrepair.batch_service_tool";
    internal const string DeepModuleId = "pcrepair.deep_disassembly_module";
    internal const string DeepModuleType = "MODULE_TYPE_PCREPAIR_DEEP_SERVICE";
    private static readonly ItemAttachment[] behavior = { new PassiveMaterialAttachment(), new SavedSpriteAttachment() };

    internal static IEnumerable<ItemDefinition> Definitions()
    {
        yield return new ItemDefinition(Id, "common_electronic", (item, values) => InitializeMachine(item), behavior);
        yield return new ItemDefinition(DeepModuleId, "common_electronic", (item, values) => InitializeModule(item), behavior);
    }
    private static void InitializeMachine(GameItem item)
    {
        SetIdentity(item, Id, "production.batch_service_tool.name", "production.batch_service_tool.description", 120, 4, 3);
        item.SetGameItemType("MACHINE");
        item.EnableTag("CONTAINER_TAG", false);
        item.EnableTag("STANDARD_MACHINE_TAG", false);
        MachineryHelper.InitMachinery(item, 0);
        // This tool has no automatic cycle, ordinary material slots, or hopper IO.
        item.onCycleEndSlotItemFunc = null;
        var controls = CreateControlWindow(item);
        item.SetContentWindow(controls.Window);
        MachineHelper.SetupBatterySlot(controls.Power, item);
        MachineHelper.SetupModuleBay(controls.Modules, item, () => SetIdlePower(item),
            new[] { "MODULE_TYPE_UNIVERSAL", DeepModuleType });
        SetIdlePower(item);
    }
    private static (PixelWindow Window, GameSlotInventory Power, GameGridInventory Modules) CreateControlWindow(GameItem item)
    {
        var power = new GameSlotInventory();
        var modules = new GameGridInventory(MachineHelper.DEFAULT_MODULE_BAY_CONFIG, MachineHelper.DEFAULT_MODULE_BAY_WIDTH);
        var preview = WorkroomItemInformation.PreviewWindow(item, power, modules);
        if (preview != null) return (preview, power, modules);
        var dashboard = new BatchServiceDashboard(item);
        var window = MachineHelper.CreateMachineryWindow(!BatchServiceWorkroomHost.CreatingWindow, MachineHelper.PowerPanel(power),
            MachineHelper.Panel(LanguageText.Get("production.service.modules"), modules, "module"), dashboard.Controls);
        window.SetTitle(LanguageText.Get("production.batch_service_tool.name"));
        ProductionMachineSkin.Apply(window);
        ProductionMachineSkin.ApplyModules(modules);
        ProductionMachineSkin.EnablePanelDrops(window);
        MachineDashboardWindow.Attach(window, dashboard.OnOpen, dashboard.OnClose);
        return (window, power, modules);
    }
    private static void InitializeModule(GameItem item)
    {
        SetIdentity(item, DeepModuleId, "production.deep_disassembly_module.name", "production.deep_disassembly_module.description", 300, 2, 2);
        ModuleHelper.InitModuleItem(item, DeepModuleType, isShipModule: false);
    }
    private static void SetIdentity(GameItem item, string id, string nameKey, string descriptionKey, long price, int width, int height)
    {
        var name = LanguageText.Get(nameKey);
        var description = LanguageText.Get(descriptionKey);
        item.identifier = id; item.identifierName = name; item.SetName(name);
        item.shortDescription = description; item.longDescription = description; item.flavorText = "";
        item.unitCount = 1; item.SetValue(price);
        item.RemoveAllGameItemType(); item.SetGameItemType(ComponentNative.SuppliesType);
        item.SetShape(new GridShapeBuilder(width, height).SetDataFill(1).Build());
        item.SetSpriteQuick("", id);
    }
    private static void SetIdlePower(GameItem item) => item.ModifyTag("machinery_drawn_power", state => state.Enable().SetInt(0));

    internal static bool CanOperate(GameItem machine) => machine != null && machine.identifier == Id && machine.unitCount == 1 &&
        !ItemSetup.Restoring && GeneralHelper.IsItemOwned(machine) && (machine.parentInventory != null || BatchServiceWorkroomHost.IsHosted(machine)) &&
        !machine.IsTag("ITEM_BEHIND_LOCK_TAG") && MachineHelper.GetBatterySlot(machine) != null && MachineHelper.GetModuleInv(machine) != null;
    internal static bool HasDeepModule(GameItem machine) => machine != null && machine.identifier == Id &&
        MachineHelper.GetModuleInv(machine).childItems.Any(module => module.identifier == DeepModuleId);
    // REV16 bills only the load left after reactor supply. REV13 bills the full load.
    private static readonly Func<int, int>? BilledEnergy = typeof(CurrentConverterHelper)
        .GetMethod("GetBilledEnergy", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic,
            null, new[] { typeof(int) }, null)?.CreateDelegate(typeof(Func<int, int>)) as Func<int, int>;
    internal static int PowerCost(GameItem machine) => ConverterCost(MachineHelper.GetBatterySlot(machine)?.childItem, 2);

    internal static int ConverterCost(GameItem? source, int energy) =>
        source != null && !CurrentConverterHelper.isNightCycle && CurrentConverterHelper.IsCurrentConverter(source)
            ? CurrentConverterHelper.ToCredits(BilledEnergy?.Invoke(energy) ?? energy, CurrentConverterHelper.GetRate(source)) : 0;
    internal static bool CanPower(GameItem machine) => CanOperate(machine) &&
        PowerHelper.CanDrawPowerSource(MachineHelper.GetBatterySlot(machine).childItem, 2);
    internal static bool UsePower(GameItem machine)
    {
        if (!CanOperate(machine)) return false;
        var source = MachineHelper.GetBatterySlot(machine).childItem;
        if (source == null || !PowerHelper.DrawPowerSource(source, 2)) return false;
        try { MachineHelper.OnMachineActioned(machine, MachineHelper.GetModuleInv(machine)); }
        finally { SetIdlePower(machine); }
        return true;
    }
}
