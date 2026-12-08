using System.Linq;
using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;

namespace PCExpansion;

internal static class ProductionNightHooks
{
    internal static void ReportMachineFailure(WorkroomDriver? driver, string stage, int identity, Exception error, bool advanced = false)
    {
        Core.Log?.Error("[生产设备] " + stage + "失败，设备 " + identity + "：" + error);
        if (driver != null && ReferenceEquals(driver, WorkroomDriver.Current))
            driver.Storage.NotifyText(advanced ? LanguageText.Get("production.cycle.committed_with_warning") : ProductionCycleMachine.ReasonText("failed"));
    }

    // EndDay calculates the service price. EndNight can also be entered from a
    // saved closed shop, so restore the same room machines at either boundary.
    private static void Prepare(PlayerStore store)
    {
        var driver = WorkroomDriver.Current;
        if (driver == null || !driver.Enabled || !driver.Storage.SessionMatches(store)) return;
        try { BatchServiceWorkroomHost.PrepareHostedNight(); }
        catch (Exception error) { Core.Log?.Error("[生产设备] 工作间跨夜准备失败：" + error); }
    }

    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.EndDay))]
    private static class EndDay
    {
        private static void Prefix(PlayerStore __instance) => Prepare(__instance);
    }

    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.EndNight))]
    private static class EndNight
    {
        private static void Prefix(PlayerStore __instance) => Prepare(__instance);
        private static Exception? Finalizer(Exception? __exception)
        {
            try { BatchServiceWorkroomHost.CompleteHostedNight(); }
            catch (Exception error) { Core.Log?.Error("[生产设备] 工作间跨夜归存失败：" + error); }
            return __exception;
        }
    }

    // Window 2 begins immediately after native machines have received their
    // ordinary cycle. Converters still consider this a paid nightly cycle.
    [HarmonyPatch(typeof(HopperHelper), nameof(HopperHelper.RunWindow))]
    private static class AfterMachineCycle
    {
        private static void Prefix(int window)
        {
            if (window != 2 || !CurrentConverterHelper.isNightCycle) return;
            try { BatchServiceWorkroomHost.CycleHosted(); }
            catch (Exception error) { Core.Log?.Error("[生产设备] 工作间机器周期失败：" + error); }
        }
    }

    [HarmonyPatch(typeof(CurrentConverterHelper), nameof(CurrentConverterHelper.UpdateServiceCost))]
    private static class ConverterBill
    {
        private static List<GameItem> IncludeRoomConverters(List<GameItem> storeItems)
        {
            var driver = WorkroomDriver.Current;
            try { BatchServiceWorkroomHost.AppendHostedItems(storeItems); }
            catch (Exception error) { ReportMachineFailure(driver, "枚举工作间转换器", 0, error); }

            var production = driver?.Production;
            foreach (var item in storeItems)
            {
                if (!ProductionCycleMachine.IsMachine(item.identifier)) continue;
                try
                {
                    var powered = ProductionCycleMachine.PowerOn(item) && production?.PausedForMissingRecipe(item.uniqueId) != true;
                    ProductionCycleMachine.SetOperatingLoad(item, powered);
                }
                catch (Exception error) { ReportMachineFailure(driver, "读取计费用电", item.uniqueId, error); }
            }
            return storeItems;
        }

        // Add only to this local billing enumeration, before the game's single
        // ceiling over all converters. Inventory, trade and insurance stay native.
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var source = instructions.ToList();
            var result = new List<CodeInstruction>();
            var enumerate = AccessTools.Method(typeof(PlayerStore), nameof(PlayerStore.FindAllItem), new[] { typeof(bool) });
            var include = AccessTools.Method(typeof(ConverterBill), nameof(IncludeRoomConverters));
            var matches = 0;
            foreach (var instruction in source.Select(op => new CodeInstruction(op)))
            {
                result.Add(instruction);
                if (instruction.Calls(enumerate))
                {
                    matches++;
                    result.Add(new CodeInstruction(OpCodes.Call, include));
                }
            }
            if (matches != 1) return PatchCompatibility.Keep(source, "converter billing");
            return result;
        }
    }
}
