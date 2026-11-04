using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

// All mutations apply to caller-owned private plans. Publish only after the entire plan
// succeeds and the coordinator rechecks source/session/revision and validates storage.
internal static class PlacementRecords
{
    internal static WorkroomStorageState.Origin Remember(WorkroomStorageState.Record record) =>
        record.Place == "slot" && record.ReturnTo != null ? record.ReturnTo : new()
        { Place = record.Place, X = record.X, Y = record.Y, Orientation = record.Item.Orientation, Flipped = record.Item.Flipped };
    internal static void FillSlot(List<WorkroomStorageState.Record> next, Dictionary<string, WorkroomStorageState.Record> staged,
        WorkroomStorageState.Record record, string slot, WorkroomItemCodec.Snapshot item, WorkroomStorageState.Origin? returnTo = null)
    {
        if (record.Item.Count != 1) throw new InvalidOperationException("装配只支持独立单件。");
        var replacement = WorkroomStorageState.Copy(record, "slot", slot, item);
        replacement.ReturnTo = returnTo ?? Remember(record);
        replacement.HasReturnTo = true;
        var index = next.FindIndex(r => r.Id == record.Id);
        if (index < 0 || !ReferenceEquals(next[index], record)) throw new InvalidOperationException("拆件来源记录已变化。");
        next[index] = replacement;
        staged[slot] = replacement;
    }
    internal static WorkroomStorageState.Record ReturnManaged(List<WorkroomStorageState.Record> next,
        List<WorkroomStorageState.Record> deferredRoom, WorkroomStorageState.Record record,
        Func<WorkroomItemCodec.Snapshot, int, WorkroomItemCodec.Snapshot> reorient)
    {
        var origin = record.ReturnTo;
        var copy = WorkroomStorageState.Copy(record, origin?.Place == "box" ? "box" : "room", "");
        if (origin?.Place == "box") next.Add(copy);
        else
        {
            copy.Item = reorient(copy.Item, origin?.Orientation ?? copy.Item.Orientation);
            if (origin?.Place != "room" || !WorkroomStorageState.PlaceAt(next, copy, origin.X, origin.Y))
                deferredRoom.Add(copy);
        }
        return copy;
    }
    internal static bool ConsumeMaterial(List<WorkroomStorageState.Record> next, string id, int count, Func<WorkroomStorageState.Record, string, bool> usable)
    {
        if (count <= 0) throw new InvalidOperationException("维修耗材数量或类别无效。");
        // Edit only the private plan; consume independent single-item records.
        var selected = next.Where(record => usable(record, id)).OrderBy(record => record.Place == "room" ? 0 : 1).ToArray();
        if (selected.Length < count) return false;
        var remaining = count;
        foreach (var record in selected)
        {
            if (remaining == 0) break;
            var index = next.FindIndex(value => value.Id == record.Id);
            next.RemoveAt(index);
            remaining--;
        }
        return remaining == 0;
    }
}
