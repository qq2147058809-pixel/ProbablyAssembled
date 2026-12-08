using System;
using Newtonsoft.Json.Linq;
using PCExpansion.Logic.Benchmark;

namespace PCExpansion;

// Temporary native objects belong here until both capture and cleanup complete.
// Neither this module nor native Refresh publishes custody state.
internal static class MachineSnapshot
{
    internal static WorkroomItemCodec.Snapshot? Assemble(WorkroomItemCodec.Snapshot source,
        WorkroomMachineAssembly.MachineInfo info, Func<bool> current) => Assemble(source, info, current, null);

    internal static WorkroomItemCodec.Snapshot? Assemble(WorkroomItemCodec.Snapshot source,
        WorkroomMachineAssembly.MachineInfo info, Func<bool> current, BenchmarkReport? preview)
    {
        if (source.Identifier != info.Body.Identifier || source.Nodes[0].UniqueId != info.Body.Nodes[0].UniqueId)
            throw new InvalidOperationException("机器本体与装配记录身份不一致。");
        WorkroomMachineAssembly.ValidateInfo(info, info.Body.Identifier, info.Body.Nodes[0].UniqueId);
        // A previously assembled source retains an old V3 modified-state record.
        // Rebuild from its saved bare body, preserving the same native root.
        var candidate = Restore(info.Body);
        try
        {
            if (!current()) return null;
            MachineBenchmarkRecord.RecordNew(info, preview);
            candidate.Root.EnableTag(WorkroomMachineAssembly.Tag, false);
            candidate.Root.state.GetTag(WorkroomMachineAssembly.Tag).SetString(ItemSnapshotCodec.Encode(info));
            WorkroomMachineAssembly.Refresh(candidate.Root);
            if (!current()) return null;
            var snapshot = Capture(candidate);
            if (snapshot.Nodes[0].Machine == null) throw new InvalidOperationException("整机快照回读失败。");
            PreserveExtensions(info.Body, snapshot);
            return current() ? snapshot : null;
        }
        finally { Destroy(candidate); }
    }
    internal static WorkroomItemCodec.Snapshot? EmptyCrate(WorkroomItemCodec.Snapshot source, Func<bool> current)
    {
        var candidate = Restore(source);
        try
        {
            if (!current()) return null;
            var item = candidate.Root;
            if (WorkroomMachineAssembly.Sealed(source)) CaseUnboxing.ReleaseWorkroomLock(item);
            WorkroomCrateContents.Clear(item);
            item.DisableTag(WorkroomMachineAssembly.Tag, false);
            // This is an explicit empty-shell transformation, not a new item setup.
            ComponentItemDefinitions.ApplyWhole(item, source.Identifier);
            item.RemoveItemFeatureByID(CaseEconomy.MachinePriceFeatureId);
            if (!current()) return null;
            var snapshot = Capture(candidate);
            PreserveExtensions(source, snapshot);
            return current() ? snapshot : null;
        }
        finally { Destroy(candidate); }
    }
    private static void PreserveExtensions(WorkroomItemCodec.Snapshot source, WorkroomItemCodec.Snapshot target)
    {
        target.Extra = (JObject)source.Extra.DeepClone();
        target.Footprint.Extra = (JObject)source.Footprint.Extra.DeepClone();
    }
    private static WorkroomItemCodec.Candidate Restore(WorkroomItemCodec.Snapshot source) => WorkroomItemCodec.Restore(source);
    private static WorkroomItemCodec.Snapshot Capture(WorkroomItemCodec.Candidate candidate)
    {
        var snapshot = WorkroomItemCodec.Capture(candidate.Root, out var nodes);
        candidate.Nodes = nodes;
        return snapshot;
    }
    private static void Destroy(WorkroomItemCodec.Candidate candidate)
    {
        WorkroomItemCodec.Destroy(candidate);
        if ((WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).CandidateCleanupPending) throw new InvalidOperationException("临时机器实体尚未清理，保留来源。");
    }
}
