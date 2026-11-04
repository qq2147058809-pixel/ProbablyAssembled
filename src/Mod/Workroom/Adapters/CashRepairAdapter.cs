using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using PCExpansion.FormalR02;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

internal static class CashRepairAdapter
{
    internal static ICashRepairCommand Prepare(PlayerStore owner, int expectedCash, long epoch, long revision,
        IReadOnlyList<WorkroomStorageState.Record> next, Action requireCurrent)
    {
        var driver = WorkroomDriver.Current ?? throw new InvalidOperationException("现金维修Driver未接入。");
        if (!driver.Enabled || !ReferenceEquals(NativeGameAccess.ExistingStore, owner) ||
            !driver.Storage.SessionMatches(owner) || owner.GetCash() != expectedCash)
            throw new InvalidOperationException("现金维修所有者或报价余额已变化。");
        requireCurrent();
        var proof = driver.Storage.PrepareExternalReplacement(next, epoch, revision);
        return new Command(driver, proof, requireCurrent);
    }

    private sealed class Command : ICashRepairCommand
    {
        private readonly WorkroomDriver driver;
        private readonly FormalStoragePublication proof;
        private readonly Action requireCurrent;
        private bool published;
        internal Command(WorkroomDriver driver, FormalStoragePublication proof, Action requireCurrent)
        { this.driver = driver; this.proof = proof; this.requireCurrent = requireCurrent; }

        // Recovery can finish on a stopped environment, but never on another
        // driver, account, run, slot or admitted storage epoch.
        public bool IsCurrent => ReferenceEquals(WorkroomDriver.Current, driver) &&
            ReferenceEquals(driver.Storage.Writer, proof.Writer) &&
            ReferenceEquals(NativeGameAccess.ExistingStore, proof.Owner) &&
            driver.Storage.SessionMatches(proof.Owner) && proof.Owner.runID == proof.Run &&
            proof.Owner.saveSlotId == proof.Slot && driver.Storage.State.Epoch == proof.Epoch;
        public void RequireCurrent()
        {
            if (!driver.Enabled || !IsCurrent) throw new InvalidOperationException("现金维修上下文已失效。");
            requireCurrent();
        }
        public int GetCash() => proof.Owner.GetCash();
        public void Pay(int amount) => proof.Owner.PayMoney(amount, false);
        public void Refund(int amount) => proof.Owner.ModCash(amount, false);
        public void Publish()
        {
            if (published) throw new InvalidOperationException("同一现金维修命令不能再次发布。");
            published = true;
            RequireCurrent();
            driver.Storage.ApplyExternalPublication(proof);
            BusinessRuntime.Wake();
        }
        public CashRepairOutcome Inspect() => IsCurrent
            ? driver.Storage.InspectForwardPublication(proof) : CashRepairOutcome.Unknown;
    }
}

// Both native outer callers mutate UI/travel state before OnLeaveStore and
// continue after it. Reject at their own entry, before those side effects.
[HarmonyPatch]
internal static class CashRepairLeavePatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var outside = typeof(MapUIManager).GetMethod("OnGoingOutside", flags, null, new[] { typeof(AfterhourLocation) }, null);
        var transit = typeof(MapUIManager).GetMethod("<OpenUI>b__38_0", flags, null, Type.EmptyTypes, null);
        if (outside == null || transit == null || outside.ReturnType != typeof(void) || transit.ReturnType != typeof(void) ||
            outside.IsGenericMethod || transit.IsGenericMethod)
            throw new InvalidOperationException("现金维修离店保护的原生入口不匹配。");
        return new MethodBase[] { outside, transit };
    }

    [HarmonyPriority(Priority.First)]
    private static bool Prefix()
    {
        if (!(WorkroomDriver.Current?.CashRepair.Pending ?? false) && !WorkroomDriver.PartProcessingPending && !WorkroomDriver.RecyclingPending && !WorkroomDriver.ComponentAssemblyPending && !WorkroomDriver.MachineAssemblyPending && !WorkroomDriver.PlacementPending && !WorkroomDriver.CollectionRoomPending && !WorkroomDriver.CollectionRewardPending && !WorkroomDriver.CollectionBusinessPending) return true;
        var driver = WorkroomDriver.Current;
        var audio = driver?.RoomAudio;
        if (WorkroomDriver.RecoverProcessing()) return true;
        try
        {
            if (WorkroomDriver.CollectionRoomPending || WorkroomDriver.CollectionRewardPending || WorkroomDriver.CollectionBusinessPending) driver?.Storage.NotifyText(LanguageText.Get("collection.ui.unavailable"));
            else if (WorkroomDriver.RecyclingPending) driver?.Storage.NotifyText(BatchRecyclingAdapter.Label("unavailable"));
            else WorkroomComponentAssembly.Notice(audio, (WorkroomDriver.ComponentAssemblyPending || WorkroomDriver.MachineAssemblyPending) ? "unavailable" : "processing_cash_recovery");
        }
        catch { /* Optional feedback cannot release the original receipt or admit travel. */ }
        return false;
    }
}
