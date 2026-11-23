using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
namespace PCExpansion;
internal static class NpcStoriesHooks
{
    [HarmonyPatch(typeof(StoreReputation))]
    internal static class SecurityThresholdPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            // Both faction-ID overloads delegate to these mutation methods.
            yield return AccessTools.DeclaredMethod(typeof(StoreReputation), nameof(StoreReputation.ModReputation), new[] { typeof(double) });
            yield return AccessTools.DeclaredMethod(typeof(StoreReputation), nameof(StoreReputation.ModReputationRaw), new[] { typeof(double) });
        }
        private static void Observe(string phase)
        {
            try
            {
                var driver = WorkroomDriver.Current;
                var store = PlayerStore.Instance;
                if (store != null) driver?.NpcStories.SecurityChanged(store);
            }
            catch (Exception error) { Report(phase, error); }
        }
        private static void Report(string phase, Exception error)
        {
            Core.Log?.Error("治安声望附加处理失败（" + phase + "）：" + error);
        }
        private static void Prefix() => Observe("变更前");
        private static Exception? Finalizer(Exception? __exception)
        {
            Observe("变更后");
            try { BusinessRuntime.Wake(); }
            catch (Exception error) { Report("唤醒", error); }
            return __exception;
        }
    }
}
