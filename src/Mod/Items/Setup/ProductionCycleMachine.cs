using System;
using System.Collections.Generic;
using System.Globalization;

namespace PCExpansion;

/// <summary>Native inventories and power for the durable production and research machines.</summary>
internal static class ProductionCycleMachine
{
    internal const string ScannerId = "pcrepair.component_scanner", FormerId = "pcrepair.case_former",
        MillId = "pcrepair.parts_mill", PackagerId = "pcrepair.chip_packager";
    private const string BoostNonce = "PCREPAIR_PRODUCTION_BOOST_NONCE";
    private static readonly HashSet<GameItem> activeCycles = new();
    private static readonly ItemAttachment[] behavior = { new PassiveMaterialAttachment(), new SavedSpriteAttachment() };
    internal static bool IsMachine(string id) => id is ScannerId or FormerId or MillId or PackagerId;
    internal static bool IsTurboTool(string id) => id is "turbo_booster" or "turbo_booster_adv" or "turbo_booster_hypertech";
    internal static IEnumerable<ItemDefinition> Definitions()
    {
        yield return new ItemDefinition(ScannerId, "common_electronic", (item, _) => Initialize(item, ScannerId), behavior);
        yield return new ItemDefinition(FormerId, "common_electronic", (item, _) => Initialize(item, FormerId), behavior,
            initializeNew: item => SetPower(item, false));
        yield return new ItemDefinition(MillId, "common_electronic", (item, _) => Initialize(item, MillId), behavior,
            initializeNew: item => SetPower(item, false));
        yield return new ItemDefinition(PackagerId, "common_electronic", (item, _) => Initialize(item, PackagerId), behavior,
            initializeNew: item => SetPower(item, false));
    }
    private static void Initialize(GameItem item, string id)
    {

        var name = id == ScannerId ? LanguageText.Get("production.component_scanner.name") : Name(Kind(id)!.Value);
        var description = id switch
        {
            ScannerId => LanguageText.Get("production.component_scanner.description"),
            FormerId => LanguageText.Get("production.case_former.description"),
            MillId => LanguageText.Get("production.parts_mill.description"),
            _ => LanguageText.Get("production.chip_packager.description")
        };
        item.identifier = id; item.identifierName = name; item.SetName(name);
        item.shortDescription = description; item.longDescription = description; item.flavorText = "";
        item.unitCount = 1; item.SetValue(id switch { ScannerId => 1200, FormerId => 1600, MillId => 2000, _ => 3000 });
        item.RemoveAllGameItemType(); item.SetGameItemType(ComponentNative.SuppliesType);
        item.SetShape(new GridShapeBuilder(3, id is MillId or PackagerId ? 2 : 3).SetDataFill(1).Build()); item.SetSpriteQuick("", id);
        item.EnableTag("CONTAINER_TAG", false); item.EnableTag("STANDARD_MACHINE_TAG", false);
        item.EnableTag(MachineTurboBoosterAdv.TURBO_BOOST_ELIGIBLE_TAG);
        MachineryHelper.InitMachinery(item, BasePower(id));
        MachineProgressHelper.InitProgressTypeMachine(item, 100, useDefaultTooltip: false);
        var controls = CreateControlWindow(item);
        item.SetContentWindow(controls.Window);
        MachineHelper.SetupBatterySlot(controls.Power, item);
        MachineHelper.SetupModuleBay(controls.Modules, item, () => RefreshPower(item), new[] { "MODULE_TYPE_UNIVERSAL" });
        item.onCycleEndSlotItemFunc = (machine, _, _) => Cycle(machine);
        RefreshPower(item);
    }
    private static (PixelWindow Window, GameSlotInventory Power, GameGridInventory Modules) CreateControlWindow(GameItem item)
    {
        var power = new GameSlotInventory();
        var modules = new GameGridInventory(MachineHelper.DEFAULT_MODULE_BAY_CONFIG, MachineHelper.DEFAULT_MODULE_BAY_WIDTH);
        var preview = WorkroomItemInformation.PreviewWindow(item, power, modules);
        if (preview != null) return (preview, power, modules);
        var dashboard = new ProductionCycleDashboard(item);
        var window = MachineHelper.CreateMachineryWindow(!BatchServiceWorkroomHost.CreatingWindow, MachineHelper.PowerPanel(power),
            MachineHelper.Panel(LanguageText.Get("production.service.modules"), modules, "module"), dashboard.Controls);
        window.SetTitle(item.name);
        ProductionMachineSkin.Apply(window); ProductionMachineSkin.ApplyModules(modules);
        ProductionMachineSkin.EnablePanelDrops(window);
        MachineDashboardWindow.Attach(window, dashboard.OnOpen, dashboard.OnClose);
        return (window, power, modules);
    }
    internal static bool CanOperate(GameItem machine) => machine != null && IsMachine(machine.identifier) && machine.unitCount == 1 &&
        !ItemSetup.Restoring && GeneralHelper.IsItemOwned(machine) &&
        (machine.parentInventory != null || BatchServiceWorkroomHost.IsHosted(machine)) &&
        !machine.IsTag("ITEM_BEHIND_LOCK_TAG") && !machine.IsTag(MachineBrokenHelper.BROKEN_MACHINE_TAG) && MachineHelper.GetBatterySlot(machine) != null && MachineHelper.GetModuleInv(machine) != null;
    internal static ProductionMachine? Kind(string id) => id switch
    {
        FormerId => ProductionMachine.CaseFormer, MillId => ProductionMachine.PartsMill,
        PackagerId => ProductionMachine.ChipPackager, _ => null
    };
    internal static string Name(ProductionMachine machine) => machine switch
    {
        ProductionMachine.CaseFormer => LanguageText.Get("production.case_former.name"),
        ProductionMachine.PartsMill => LanguageText.Get("production.parts_mill.name"),
        ProductionMachine.ChipPackager => LanguageText.Get("production.chip_packager.name"),
        _ => throw new ArgumentOutOfRangeException(nameof(machine))
    };
    internal static int BasePower(string id) => id switch
    {
        ScannerId => 12, FormerId => 18, MillId => 24, PackagerId => 32,
        _ => throw new InvalidOperationException("生产设备型号无效。")
    };
    internal static int WorkPoints(GameItem machine) => Math.Max(0, 100 + MachineryHelper.GetCurrentPerformanceBonus(machine));
    internal static bool PowerOn(GameItem machine) => Kind(machine.identifier) == null || NativePowerOn(machine);
    private static bool NativePowerOn(GameItem machine) =>
        !machine.IsTag(MachineryHelper.IS_MACHINERY_POWERED) || machine.GetTagReadonly(MachineryHelper.IS_MACHINERY_POWERED).GetBool();
    internal static void SetPower(GameItem machine, bool on)
    {
        if (Kind(machine.identifier) == null) throw new InvalidOperationException("仅制造设备使用该开关。");
        machine.ModifyTag(MachineryHelper.IS_MACHINERY_POWERED, tag => tag.Enable().SetBool(on));
        RefreshPower(machine);
    }
    internal static int OperatingPower(GameItem machine)
    {
        var basis = BasePower(machine.identifier);
        var efficiency = machine.GetTagReadonly("TOTAL_PERCENTAGE_POWER_BONUS_INT").GetInt();
        return EffectivePower(basis, efficiency);
    }
    private static int EffectivePower(int basis, int efficiency) => Math.Max(1, basis - basis * efficiency / 100);

    internal static void RefreshPower(GameItem machine) => SetOperatingLoad(machine, PowerOn(machine));

    internal static void SetOperatingLoad(GameItem machine, bool enabled)
    {
        var basis = enabled ? BasePower(machine.identifier) : 0;
        var power = enabled ? OperatingPower(machine) : 0;
        WriteNativeLoad(machine, basis, power);
    }

    private static void RefreshCommittedPower(GameItem machine, ProductionRuntime runtime)
    {
        var basis = BasePower(machine.identifier);
        bool enabled;
        int efficiency;
        try
        {
            enabled = NativePowerOn(machine);
            efficiency = enabled ? machine.GetTagReadonly("TOTAL_PERCENTAGE_POWER_BONUS_INT").GetInt() : 0;
        }
        catch (Exception error) { runtime.BoundaryFailure(null, "读取设备功耗标签", error, true); return; }

        var power = enabled ? EffectivePower(basis, efficiency) : 0;
        try { WriteNativeLoad(machine, enabled ? basis : 0, power); }
        catch (Exception error) { runtime.BoundaryFailure(null, "同步设备功耗标签", error, true); }
    }

    private static void WriteNativeLoad(GameItem machine, int basis, int power)
    {
        // Native module recalculation starts from this backup. A powered-down machine
        // must not recover its operating load when a module is moved or loaded.
        if (machine.GetTagReadonly(MachineryHelper.MACHINERY_DRAWN_POWER_BASE).GetInt() != basis)
            machine.ModifyTag(MachineryHelper.MACHINERY_DRAWN_POWER_BASE, tag => tag.Enable().SetInt(basis));
        if (machine.GetTagReadonly("machinery_drawn_power").GetInt() != power)
            machine.ModifyTag("machinery_drawn_power", tag => tag.Enable().SetInt(power));
    }
    internal static void SyncLock(GameItem machine, bool locked)
    {
        if (locked) MachineHelper.LockModuleInv(machine); else MachineHelper.UnlockModuleInv(machine);
    }
    internal static string ReasonText(string reason) => reason.Length == 0 ? "" : LanguageText.Get("production.reason." + reason);
    internal static void Cycle(GameItem machine)
    {
        var driver = WorkroomDriver.Current;
        if (driver?.Enabled == true) ExecuteCycle(driver, machine, null, null);
    }

    internal static bool UseTurbo(WorkroomDriver driver, GameItem machine, GameItemElement tool,
        WorkroomStorageState.Record? storedTool = null)
    {
        if (!driver.Enabled || !WorkroomNativeContext.InventoryTransferAllowed() || driver.Storage.Busy ||
            CurrentConverterHelper.isNightCycle || !CanOperate(machine) || !PowerOn(machine) ||
            tool.unitCount != 1 || !IsTurboTool(tool.identifier) ||
            tool.mayThisTargetItemFunc == null || tool.canThisTargetItemFunc == null || tool.onThisTargetItemFunc == null ||
            !tool.mayThisTargetItemFunc.InvokeAllReduce(tool, machine, InvokeFuncExtensions.BoolReduceOR) ||
            !tool.canThisTargetItemFunc.InvokeAllReduce(tool, machine, InvokeFuncExtensions.BoolReduceOR))
        {
            driver.Storage.NotifyText(ReasonText("waiting"));
            return false;
        }
        return ExecuteCycle(driver, machine, tool, storedTool);
    }

    internal static void ApplyTurboTool(GameItemElement tool, GameItem machine)
    {
        // The production command owns the cycle. Preserve the original tool's
        // consumption and charge effects without dispatching a second cycle.
        var early = machine.onCycleEndEarlySlotItemFunc;
        var cycle = machine.onCycleEndSlotItemFunc;
        machine.onCycleEndEarlySlotItemFunc = null;
        machine.onCycleEndSlotItemFunc = null;
        try { tool.onThisTargetItemFunc.Invoke(tool, machine); }
        finally
        {
            machine.onCycleEndEarlySlotItemFunc = early;
            machine.onCycleEndSlotItemFunc = cycle;
        }
    }

    private static bool ExecuteCycle(WorkroomDriver driver, GameItem machine, GameItemElement? tool, WorkroomStorageState.Record? storedTool)
    {
        var runtime = new ProductionRuntime(driver, machine);
        if (!activeCycles.Add(machine)) return false;
        var drewPower = false;
        var advanced = false;
        string reason;
        try
        {
            advanced = RunCycle(driver, machine, tool, storedTool, runtime, ref drewPower, out reason);
            if (advanced)
            {
                try { MachineHelper.OnMachineActioned(machine, MachineHelper.GetModuleInv(machine)); }
                catch (Exception error) { runtime.BoundaryFailure(null, "设备模块回调", error, true); }
                RefreshCommittedPower(machine, runtime);
                var locked = runtime.Read().Locked;
                try { SyncLock(machine, locked); }
                catch (Exception error) { runtime.BoundaryFailure(null, "同步设备锁", error, true); }
            }
        }
        finally
        {
            try
            {
                if (drewPower) BatchServiceWorkroomHost.FlushProductionCycle(machine,
                    error => runtime.BoundaryFailure(null, "周期归存", error, advanced));
            }
            finally { activeCycles.Remove(machine); }
        }
        if (reason == ProductionRuntime.CommittedWarning && runtime.Current)
            driver.Storage.NotifyText(LanguageText.Get("production.cycle.committed_with_warning"));
        return advanced;
    }

    private static bool RunCycle(WorkroomDriver driver, GameItem machine, GameItemElement? tool,
        WorkroomStorageState.Record? storedTool, ProductionRuntime runtime, ref bool drewPower, out string reason)
    {
        reason = "";
        bool Wait(string rejection)
        {
            if (tool != null) driver.Storage.NotifyText(ReasonText(rejection));
            return false;
        }
        if (tool == null && (!CanOperate(machine) || !PowerOn(machine))) return false;
        var points = WorkPoints(machine);
        var quality = MachineryHelper.GetCurrentQualityBonus(machine);
        RefreshPower(machine);
        if (points == 0 || !MachineHelper.CanPower(machine)) return Wait("waiting");
        var store = NativeGameAccess.ExistingStore!;
        string cycleId;
        var nonce = 0;
        if (CurrentConverterHelper.isNightCycle)
            cycleId = "night:" + store.runID + ":" +
                StoreStation.GetDayCounter().ToString(CultureInfo.InvariantCulture) + ":" + machine.uniqueId;
        else
        {
            nonce = checked(machine.GetTagReadonly(BoostNonce).GetInt() + 1);
            cycleId = "boost:" + machine.uniqueId + ":" + nonce.ToString(CultureInfo.InvariantCulture);
        }
        if (!runtime.CanAdvance(cycleId, quality)) return Wait("waiting");
        var source = MachineHelper.GetBatterySlot(machine).childItem;
        var immediateFee = BatchServiceMachine.ConverterCost(source, MachineryHelper.GetMachinePowerUsage(machine));
        if (store.GetCash() < runtime.Read().StartFee + immediateFee) return Wait("missing_cash");
        var batterySlot = MachineHelper.GetBatterySlot(machine);
        try { drewPower = MachineHelper.TryDrawCyclePower(machine, batterySlot); }
        catch (Exception error)
        {
            drewPower = true; // The native source may have spent power before throwing.
            runtime.BoundaryFailure(cycleId, "周期用电", error);
            return false;
        }
        finally
        {
            if (drewPower && nonce != 0) machine.ModifyTag(BoostNonce, tag => tag.Enable().SetInt(nonce));
        }
        if (!drewPower) return Wait("waiting");
        var advanced = tool == null
            ? runtime.Advance(cycleId, points, quality, out reason)
            : runtime.AdvanceTurbo(cycleId, points, quality, tool, storedTool, out reason);
        if (!advanced && reason.Length != 0 && reason != "failed") driver.Storage.NotifyText(ReasonText(reason));
        return advanced;
    }
}
