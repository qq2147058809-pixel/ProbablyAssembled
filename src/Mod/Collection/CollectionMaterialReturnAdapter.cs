using System;
using System.Collections.Generic;
using System.Linq;
namespace PCExpansion;
internal static class CollectionMaterialReturnAdapter
{
    // UsableMaterial deliberately accepts individual units only. Restore one
    // actually removed record, with its original UUID, instead of making a copy
    // or invoking a native factory. No extra inventory space is needed.
    internal static void ReturnMaterial(List<WorkroomStorageState.Record> next,
        IReadOnlyList<WorkroomStorageState.Record> before, WorkroomItemCodec.Snapshot source,
        IReadOnlyDictionary<string, int> consumed)
    {
        if (consumed.Count == 0) return;
        var effects = WorkroomDriver.Current?.CollectionEffects.Current;
        if (effects?.Ready != true) throw new InvalidOperationException("收藏返料效果快照不可用。");
        if (effects.Benefits.MaterialReturnChancePercent == 0) return;
        var owner = PlayerStore.Instance ?? throw new InvalidOperationException("返料存档所有者缺失。");
        var returned = ReturnChoice(owner.runID ?? "", owner.saveSlotId, source, consumed,
            effects.Benefits.MaterialReturnChancePercent);
        if (returned == null) return;
        var remainingIds = new HashSet<string>(next.Select(value => value.Id), StringComparer.Ordinal);
        var removed = before.Where(value => !remainingIds.Contains(value.Id)).ToArray();
        foreach (var requirement in consumed)
            if (requirement.Value <= 0 || removed.Count(value => WorkroomComponentParts.UsableMaterial(value, requirement.Key)) != requirement.Value)
                throw new InvalidOperationException("返料凭据与实际扣除材料不一致。");
        var refund = removed.First(value => WorkroomComponentParts.UsableMaterial(value, returned));
        next.Add(refund);
    }

    // A stable transaction seed survives a failed write and reload. Previews,
    // cancellation, time and UI revisions never enter the draw. The same physical
    // damage snapshot and recipe have the same outcome within the same save.
    internal static string? ReturnChoice(string run, int slot, WorkroomItemCodec.Snapshot source,
        IReadOnlyDictionary<string, int> consumed, int chance)
    {
        if (chance is < 0 or > 100 || consumed.Count == 0 || consumed.Any(pair => pair.Value <= 0))
            throw new InvalidOperationException("材料返还概率或数量无效。");
        var recipe = consumed.OrderBy(pair => pair.Key, StringComparer.Ordinal).ToArray();
        var seed = WorkroomJson.Serialize(new { Version = 1, Run = run, Slot = slot, Source = ReturnSource(source), Recipe = recipe },
            WorkroomStorageState.JsonOptions);
        return CollectionMaterialReturn.Choose(seed, recipe, chance);
    }

    // Reorient changes exactly these three fields. Undo that legal display
    // rotation only; identity, damage, recipe and all other saved bytes remain
    // part of the draw. This detached projection never changes the held item.
    private static WorkroomItemCodec.Snapshot ReturnSource(WorkroomItemCodec.Snapshot source)
    {
        if (source.Orientation is < 0 or > 3) throw new InvalidOperationException("返料物品方向无效。");
        if (source.Orientation == 0) return source;
        var result = WorkroomJson.Deserialize<WorkroomItemCodec.Snapshot>(
            WorkroomJson.Serialize(source, WorkroomStorageState.JsonOptions), WorkroomStorageState.JsonOptions)
            ?? throw new InvalidOperationException("返料物品记录复制失败。");
        result.Payload = ItemSnapshotCodec.ReorientPayload(source.Payload, source.Orientation, 0);
        for (var current = source.Orientation; current != 0; current = ItemPose.Turn(current, false))
        {
            var shape = result.Footprint;
            var rotated = ItemPose.Rotate(shape.Width, shape.Height, shape.Cells, false);
            result.Footprint = new WorkroomItemCodec.Shape { Width = rotated.Width, Height = rotated.Height, Cells = rotated.Cells };
        }
        result.Orientation = 0;
        return result;
    }

}
