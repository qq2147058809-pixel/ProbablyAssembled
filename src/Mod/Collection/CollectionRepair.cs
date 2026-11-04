using System;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace PCExpansion;

internal static class CollectionRepair
{
    internal static bool IsTarget(WorkroomItemCodec.Snapshot item) =>
        CollectionCatalog.Find(item.Identifier)?.BrokenId != null && item.Count == 1 && item.Nodes.Count == 1 &&
        item.Nodes[0].Machine == null && item.Nodes[0].Composition == null && item.Nodes[0].SlotItems.Count == 0;

    internal static WorkroomItemCodec.Snapshot RepairSnapshot(WorkroomItemCodec.Snapshot original)
    {
        var candidate = WorkroomItemCodec.Restore(original);
        WorkroomItemCodec.Snapshot repaired;
        try
        {
            CollectionItemDefinitions.ApplyRepaired(candidate.Root);
            repaired = WorkroomItemCodec.Capture(candidate.Root, out var nodes);
            candidate.Nodes = nodes;
            var definition = CollectionCatalog.Find(original.Identifier)!;
            if (repaired.Identifier != definition.IntactId || repaired.Broken || repaired.Count != 1 || repaired.Value != original.Value ||
                repaired.Nodes.Count != 1 || repaired.Nodes[0].Machine != null ||
                !WorkroomItemCodec.Identities(original).SequenceEqual(WorkroomItemCodec.Identities(repaired)) ||
                original.Nodes[0].Uuid != repaired.Nodes[0].Uuid ||
                repaired.Orientation != original.Orientation || repaired.Flipped != original.Flipped ||
                !WorkroomItemCodec.SameShape(repaired.Footprint, original.Footprint))
                throw new InvalidOperationException("修复改变了收藏实物身份、形状或结构。");
            repaired.Extra = (JObject)original.Extra.DeepClone();
            repaired.Footprint.Extra = (JObject)original.Footprint.Extra.DeepClone();
        }
        finally { WorkroomItemCodec.Destroy(candidate); }
        if ((WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).CandidateCleanupPending) throw new InvalidOperationException("收藏维修候选尚未清理。");
        // This is a distinct intact-ID native load/callback/equivalence stage.
        // Its failure must preserve the source and debit no materials.
        var verification = WorkroomItemCodec.Restore(repaired);
        WorkroomItemCodec.Destroy(verification);
        if ((WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).CandidateCleanupPending) throw new InvalidOperationException("收藏维修验证候选尚未清理。");
        return repaired;
    }
}
