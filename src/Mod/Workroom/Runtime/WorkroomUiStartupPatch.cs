using System;
using HarmonyLib;

namespace PCExpansion;

// Unity's sceneLoaded precedes Start; only a normally completed Start is a startup witness.
[HarmonyPatch(typeof(EmporiumEntry), "Start")]
internal static class WorkroomUiStartupPatch
{
    private static Exception? Finalizer(EmporiumEntry __instance, Exception? __exception)
    {
        var owner = WorkroomDriver.Current;
        if (owner?.Enabled != true) return __exception;
        if (__exception == null) owner.StartupCompleted(__instance);
        else owner.StartupFailed(__exception);
        return __exception;
    }
}
