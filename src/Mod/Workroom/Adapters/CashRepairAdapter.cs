using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Linq;
using HarmonyLib;
using PCExpansion.FormalR02;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

// Both native outer callers mutate UI/travel state before OnLeaveStore and
// continue after it. Reject at their own entry, before those side effects.
[HarmonyPatch]
internal static class CashRepairLeavePatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        return ResolveTargets(
            typeof(MapUIManager).GetMethod("OpenUI", flags, null, Type.EmptyTypes, null),
            typeof(MapUIManager).GetMethod("OnGoingOutside", flags, null, new[] { typeof(AfterhourLocation) }, null));
    }

    // The compiler ordinal changed when the game added map members. Follow the
    // actual OpenUI delegate edge, then validate the two audited callback shapes.
    internal static MethodBase[] ResolveTargets(MethodInfo? open, MethodInfo? outside)
    {
        if (outside == null || open == null || outside.ReturnType != typeof(void) || open.ReturnType != typeof(void) ||
            outside.IsGenericMethod || open.IsGenericMethod || outside.IsStatic || open.IsStatic ||
            outside.DeclaringType != open.DeclaringType || open.GetParameters().Length != 0 ||
            !outside.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(new[] { typeof(AfterhourLocation) }))
            throw new InvalidOperationException("现金维修离店保护的原生入口不匹配。");
        var map = open.DeclaringType;
        var callbacks = PatchProcessor.GetOriginalInstructions(open)
            .Where(instruction => instruction.opcode == OpCodes.Ldftn)
            .Select(instruction => instruction.operand).OfType<MethodInfo>()
            .Where(method => method.DeclaringType == map &&
                (method.Name == "<OpenUI>b__38_0" || method.Name == "<OpenUI>b__40_0")).ToArray();
        if (callbacks.Length != 1)
            throw new InvalidOperationException("现金维修离店保护未找到唯一已支持的地铁回调。");
        var transit = callbacks[0];
        if (transit.IsStatic || transit.IsGenericMethod || transit.ReturnType != typeof(void) || transit.GetParameters().Length != 0)
            throw new InvalidOperationException("现金维修离店保护的地铁回调签名不匹配。");
        var body = PatchProcessor.GetOriginalInstructions(transit);
        var leave = body.FindAll(instruction => instruction.operand is MethodInfo method &&
            method.DeclaringType == typeof(EmporiumEntry) && method.Name == "OnLeaveStore");
        var enter = body.FindIndex(instruction => instruction.operand is MethodInfo method &&
            method.DeclaringType == typeof(TransitUI) && method.Name == "Open");
        var close = body.FindIndex(instruction => instruction.operand is MethodInfo method &&
            method.DeclaringType == typeof(StoreShutterButton) && method.Name == "ForceImmediateClose");
        var departure = leave.Count == 1 ? body.IndexOf(leave[0]) : -1;
        if (enter < 0 || departure <= enter || close <= departure ||
            PatchProcessor.GetOriginalInstructions(outside).Count(instruction => instruction.operand is MethodInfo method &&
                method.DeclaringType == typeof(EmporiumEntry) && method.Name == "OnLeaveStore") != 1)
            throw new InvalidOperationException("现金维修离店保护的原生调用关系不匹配。");
        return new MethodBase[] { outside, transit };
    }

    [HarmonyPriority(Priority.First)]
    private static bool Prefix()
    {
        if (!WorkroomDriver.PartProcessingPending && !WorkroomDriver.RecyclingPending && !WorkroomDriver.ComponentAssemblyPending && !WorkroomDriver.MachineAssemblyPending && !WorkroomDriver.PlacementPending && !WorkroomDriver.CollectionRoomPending && !WorkroomDriver.CollectionRewardPending && !WorkroomDriver.CollectionBusinessPending) return true;
        var driver = WorkroomDriver.Current;
        var audio = driver?.RoomAudio;
        if (WorkroomDriver.RecoverProcessing()) return true;
        OperationNotices.Feedback(() =>
        {
            if (WorkroomDriver.CollectionRoomPending || WorkroomDriver.CollectionRewardPending || WorkroomDriver.CollectionBusinessPending) driver?.Storage.NotifyText(LanguageText.Get("collection.ui.unavailable"));
            else if (WorkroomDriver.RecyclingPending) driver?.Storage.NotifyText(BatchRecyclingAdapter.Label("unavailable"));
            else WorkroomComponentAssembly.Notice(audio, (WorkroomDriver.ComponentAssemblyPending || WorkroomDriver.MachineAssemblyPending) ? "unavailable" : "processing_cash_recovery");
        });
        return false;
    }
}
