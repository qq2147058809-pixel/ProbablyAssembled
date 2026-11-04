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
            // The string Raw overload mutates the faction directly rather than
            // calling the instance-double overload. Cover both native routes.
            foreach (var name in new[] { nameof(StoreReputation.ModReputation), nameof(StoreReputation.ModReputationRaw) })
            {
                yield return AccessTools.DeclaredMethod(typeof(StoreReputation), name, new[] { typeof(double) });
                yield return AccessTools.DeclaredMethod(typeof(StoreReputation), name, new[] { typeof(string), typeof(int), typeof(bool) });
            }
        }
        private static void Observe()
        {
            try {
                var driver=WorkroomDriver.Current;
                var store=PlayerStore.Instance;
                if (store != null) driver?.NpcStories.SecurityChanged(store);
            } catch(Exception ex) { Core.Debug("安保阈值观察暂未就绪："+ex.Message); }
        }
        private static void Prefix() => Observe();
        private static Exception? Finalizer(Exception? __exception) { Observe(); BusinessRuntime.Wake(); return __exception; }
    }
}
