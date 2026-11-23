using System;
using HarmonyLib;

namespace PCExpansion;

internal sealed partial class CollectionRewardRuntime
{
    // Observe the actual departure callback, after native intent guards and
    // scheduling, before the location or its ground inventory is disposed.
    // Travel is never rejected, retained, rescheduled or replayed here.
    internal void BeforeReturnNow()
    {
        if (executing || exposures.Count == 0) return;
        try { SettleExposures(); }
        finally { exposures.Clear(); }
    }
}

[HarmonyPatch(typeof(ModHook), "FireOnAfterhourLeaveEarly")]
internal static class CollectionRewardReturnPatch
{
    private static void Prefix()
    {
        var runtime = WorkroomDriver.Current?.CollectionRewards;
        try { runtime?.BeforeReturnNow(); }
        catch (Exception error) { runtime?.Report("departure-cleanup-ended", error); }
    }
}
