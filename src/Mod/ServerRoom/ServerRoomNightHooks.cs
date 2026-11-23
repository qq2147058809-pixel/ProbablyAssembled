using System;
using HarmonyLib;

namespace PCExpansion;

// Observe native nights without replacing their scheduling, returns or errors.
// A failed mod settlement ends that attempt and never cancels native sleep.
internal static class ServerRoomNightHooks
{
    internal sealed class Call
    {
        internal readonly ServerRoomRuntime Runtime;
        internal readonly ServerRoomRuntime.NightTicket Ticket;
        internal Call(ServerRoomRuntime runtime, ServerRoomRuntime.NightTicket ticket)
        { Runtime = runtime; Ticket = ticket; }
    }
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.EndNight))]
    internal static class EndNight
    {
        private static void Prefix(PlayerStore __instance, out Call? __state)
        {
            __state = null;
            var runtime = WorkroomDriver.Current?.ServerRoom;
            if (runtime == null || !runtime.Owns(__instance)) return;
            try
            {
                var ticket = runtime.BeforeEndNight(__instance);
                if (ticket != null) __state = new Call(runtime, ticket);
            }
            catch (Exception error) { runtime.NativeNightFailed(null, error); }
        }
        private static void Postfix(PlayerStore __instance, bool __runOriginal, Call? __state)
        { if (__runOriginal) __state?.Runtime.OriginalNightReturned(__instance, false); }
        private static Exception? Finalizer(Exception? __exception, Call? __state)
        { if (__exception != null) __state?.Runtime.NativeNightFailed(__state.Ticket, __exception); return __exception; }
    }
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.BeginDay))]
    internal static class BeginDay
    {
        private static void Prefix(PlayerStore __instance, out Call? __state)
        {
            __state = null;
            var runtime = WorkroomDriver.Current?.ServerRoom;
            if (runtime == null || !runtime.Owns(__instance)) return;
            try
            {
                var ticket = runtime.BeforeBeginDay(__instance);
                if (ticket != null) __state = new Call(runtime, ticket);
            }
            catch (Exception error) { runtime.NativeNightFailed(null, error); }
        }
        private static void Postfix(PlayerStore __instance, bool __runOriginal, Call? __state)
        {
            if (__state == null) return;
            if (!__runOriginal) { __state.Runtime.NativeNightFailed(__state.Ticket, new InvalidOperationException("原版新日被其他补丁跳过，本次模组日结结束。")); return; }
            try
            {
                __state.Runtime.OriginalNightReturned(__instance, true);
                __state.Runtime.AfterBeginDay(__state.Ticket);
            }
            catch (Exception error) { __state.Runtime.NativeNightFailed(__state.Ticket, error); }
        }
        private static Exception? Finalizer(Exception? __exception, Call? __state)
        { if (__exception != null) __state?.Runtime.NativeNightFailed(__state.Ticket, __exception); return __exception; }
    }
}
