using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;

namespace PCExpansion;

internal static class ProductionNightHooks
{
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
            try
            {
                foreach (var item in storeItems)
                    if (ProductionCycleMachine.IsMachine(item.identifier)) ProductionCycleMachine.RefreshPower(item);
                return BatchServiceWorkroomHost.AppendHostedItems(storeItems);
            }
            catch (Exception error) { Core.Log?.Error("[生产设备] 工作间转换器读取失败：" + error); return storeItems; }
        }

        // Add only to this local billing enumeration, before the game's single
        // ceiling over all converters. Inventory, trade and insurance stay native.
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var enumerate = AccessTools.Method(typeof(PlayerStore), nameof(PlayerStore.FindAllItem), new[] { typeof(bool) });
            var include = AccessTools.Method(typeof(ConverterBill), nameof(IncludeRoomConverters));
            var matches = 0;
            foreach (var instruction in instructions)
            {
                yield return instruction;
                if (instruction.Calls(enumerate))
                {
                    matches++;
                    yield return new CodeInstruction(OpCodes.Call, include);
                }
            }
            if (matches != 1) throw new InvalidOperationException("转换器计费中的物品枚举与当前游戏版本不符。");
        }
    }
}
