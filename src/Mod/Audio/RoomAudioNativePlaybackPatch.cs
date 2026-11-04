using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace PCExpansion;

// Mono has two distinct predicates. Hold both only for the exact native pause
// lease, otherwise the cassette coroutine treats Pause as a finished track.
[HarmonyPatch]
internal static class RoomAudioNativePlaybackPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        foreach (var name in new[] { "<WaitForSound>b__10_0", "<WaitForSound>b__10_1" })
        {
            var target = AccessTools.DeclaredMethod(typeof(AudioManager), name, Type.EmptyTypes)
                ?? throw new MissingMethodException(typeof(AudioManager).FullName, name);
            if (target.IsStatic || target.ReturnType != typeof(bool))
                throw new InvalidOperationException("原版音乐等待谓词签名变化：" + name);
            yield return target;
        }
    }
    internal static void ValidateInstalled()
    {
        var prefix = AccessTools.DeclaredMethod(typeof(RoomAudioNativePlaybackPatch), nameof(Prefix));
        foreach (var target in TargetMethods())
            if (Harmony.GetPatchInfo(target)?.Prefixes.Any(patch => patch.PatchMethod == prefix) != true)
                throw new InvalidOperationException("区域音频暂停保护尚未完整安装：" + target.Name);
    }

    [HarmonyPrefix]
    private static bool Prefix(AudioManager __instance, ref bool __result)
    {
        var runtime = WorkroomDriver.Current?.RoomAudio;
        if (runtime == null || !runtime.HoldsNativePlayback(__instance)) return true;
        __result = true;
        return false;
    }
}
