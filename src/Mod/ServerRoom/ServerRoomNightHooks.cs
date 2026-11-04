using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace PCExpansion;

// Exact original return markers distinguish skipped methods from completed
// native bodies, independently of later presentation postfixes.
internal static class ServerRoomNightHooks
{
    internal sealed class Call
    {
        internal readonly ServerRoomRuntime Runtime;
        internal readonly ServerRoomRuntime.NightTicket Ticket;
        internal bool Processed;
        internal Call(ServerRoomRuntime runtime, ServerRoomRuntime.NightTicket ticket)
        { Runtime = runtime; Ticket = ticket; }
    }
    private static IEnumerable<CodeInstruction> MarkReturns(IEnumerable<CodeInstruction> instructions, bool beginDay)
    {
        var count = 0;
        var marker = AccessTools.Method(typeof(ServerRoomNightHooks), beginDay ? nameof(BeginReturned) : nameof(EndReturned));
        foreach (var instruction in instructions)
        {
            if (instruction.opcode == OpCodes.Ret)
            {
                count++;
                var load = new CodeInstruction(OpCodes.Ldarg_0);
                load.labels.AddRange(instruction.labels); instruction.labels.Clear();
                yield return load;
                yield return new CodeInstruction(OpCodes.Call, marker);
            }
            yield return instruction;
        }
        if (count == 0) throw new InvalidOperationException("原版跨日入口没有可验证的正常返回。");
    }
    private static void EndReturned(PlayerStore owner) => Mark(owner, false);
    private static void BeginReturned(PlayerStore owner) => Mark(owner, true);
    private static void Mark(PlayerStore owner, bool beginDay)
    {
        var runtime = WorkroomDriver.Current?.ServerRoom;
        if (runtime == null) return;
        runtime.OriginalNightReturned(owner, beginDay);
    }
    private static void StartSleepSequence(StoreUIManager manager, bool full, Action during, Action after,
        float waitTime, float sequenceTime)
    {
        var runtime = WorkroomDriver.Current?.ServerRoom;
        if (runtime?.HasSleepRequest == true)
        {
            var actions = runtime.CaptureSleepActions(during, after);
            during = actions.During; after = actions.After;
        }
        manager.StartBlackscreenSequence(full, during, after, waitTime, sequenceTime);
    }
    [HarmonyPatch(typeof(EndOfDayUIManager), nameof(EndOfDayUIManager.OnEndDayButtonClick))]
    internal static class SleepAdmission
    {
        [HarmonyPriority(Priority.First + 200)]
        private static bool Prefix(bool __runOriginal, out ServerRoomRuntime? __state)
        {
            __state = null;
            var runtime = WorkroomDriver.Current?.ServerRoom;
            var store = NativeGameAccess.ExistingStore;
            if (!__runOriginal || runtime == null || store == null || !runtime.Owns(store)) return true;
            if (!runtime.BeforeSleep()) return false;
            __state = runtime; return true;
        }
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var original = AccessTools.Method(typeof(StoreUIManager), nameof(StoreUIManager.StartBlackscreenSequence),
                new[] { typeof(bool), typeof(Action), typeof(Action), typeof(float), typeof(float) });
            var replacement = AccessTools.Method(typeof(ServerRoomNightHooks), nameof(StartSleepSequence));
            var count = 0;
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(original))
                { count++; instruction.opcode = OpCodes.Call; instruction.operand = replacement; }
                yield return instruction;
            }
            if (count != 1) throw new InvalidOperationException("原版休息调度调用不符合唯一入口合同。");
        }
        private static void Postfix(bool __runOriginal, ServerRoomRuntime? __state)
        { if (!__runOriginal) __state?.CancelUnstartedSleep(); }
        private static Exception? Finalizer(Exception? __exception, ServerRoomRuntime? __state)
        {
            if (__exception != null && __state != null) __state.NativeNightFailed(null, __exception);
            return __exception;
        }
    }
    // These observers must still run when an earlier prefix skips the
    // original body. A bool prefix itself would be skipped by Harmony.
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.EndNight))]
    internal static class EndNight
    {
        [HarmonyPriority(Priority.First + 200)]
        private static void Prefix(PlayerStore __instance, out Call? __state)
        {
            __state = null; var runtime = WorkroomDriver.Current?.ServerRoom;
            if (runtime == null || !runtime.Owns(__instance)) return;
            // EndNight and BeginDay are inside the same native sleep Action.
            // Skipping this inner void method would let its caller continue
            // with OnDayEnd, BeginDay and SaveGame after a failed admission.
            var ticket = runtime.BeforeEndNight(__instance) ??
                throw new InvalidOperationException("原版夜晚处理的经营准入未完成。");
            __state = new Call(runtime, ticket);
        }
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) => MarkReturns(instructions, false);
        private static void Postfix(bool __runOriginal, Call? __state)
        {
            if (__state == null) return;
            if (!__runOriginal || !__state.Ticket.EndNightReturned)
                throw new InvalidOperationException("原版夜晚处理未执行。");
        }
    }
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.BeginDay))]
    internal static class BeginDay
    {
        [HarmonyPriority(Priority.First + 200)]
        private static void Prefix(PlayerStore __instance, out Call? __state)
        {
            __state = null; var runtime = WorkroomDriver.Current?.ServerRoom;
            if (runtime == null || !runtime.Owns(__instance)) return;
            var ticket = runtime.BeforeBeginDay(__instance);
            if (ticket != null) __state = new Call(runtime, ticket);
        }
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) => MarkReturns(instructions, true);
        private static void Postfix(bool __runOriginal, Call? __state)
        {
            if (__state == null) return;
            __state.Processed = true;
            if (__runOriginal && __state.Ticket.BeginDayReturned) __state.Runtime.AfterBeginDay(__state.Ticket);
            else throw new InvalidOperationException("原版新日处理未执行。");
        }
        private static Exception? Finalizer(Exception? __exception, Call? __state)
        {
            if (__state == null) return __exception;
            // A prior foreign postfix can fail before ours. The marker at ret
            // still proves the original body completed; process it once here.
            if (!__state.Processed && __state.Ticket.BeginDayReturned)
            {
                __state.Processed = true;
                try { __state.Runtime.AfterBeginDay(__state.Ticket); }
                catch (Exception failure) { __state.Runtime.NativeNightFailed(__state.Ticket, failure); }
            }
            // Preserve the original exception. The captured sleep Action is
            // the actual outer failure boundary and records it once.
            return __exception;
        }
    }
}
