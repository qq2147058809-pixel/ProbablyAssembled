using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

internal sealed partial class PlacementAdapter
{
    internal bool MoveRoom(PlacementRuntime runtime, string id, int x, int y, long expected, int? orientation)
    {
        var record = State.Find(id);
        if (!Available(expected) || record?.Place != "room") return false;
        var revision = State.Revision;
        var snapshot = WorkroomItemCodec.Reorient(record.Item, orientation ?? record.Item.Orientation);
        if (!SessionCurrent || State.Revision != revision || !ReferenceEquals(State.Find(id), record) ||
            !State.Fits(snapshot.Footprint, x, y, id)) return false;
        var replacement = WorkroomStorageState.Copy(record, "room", "", snapshot); replacement.X = x; replacement.Y = y;
        return runtime.Publish(State.Items.Select(item => item.Id == id ? replacement : item).ToList());
    }
    internal bool StoreRoom(PlacementRuntime runtime, string id, long expected, int? orientation)
    {
        var record = State.Find(id);
        if (!Available(expected) || record?.Place != "room" || record.Item.Count != 1 ||
            !WorkroomStorage.AcceptsIdentifier(record.Item.Identifier)) return false;
        var revision = State.Revision;
        var snapshot = WorkroomItemCodec.Reorient(record.Item, orientation ?? record.Item.Orientation);
        if (!SessionCurrent || State.Revision != revision || !ReferenceEquals(State.Find(id), record)) return false;
        var replacement = WorkroomStorageState.Copy(record, "box", "", snapshot);
        var result = runtime.Publish(State.Items.Select(item => item.Id == id ? replacement : item).ToList());
        if (result) NotifyStorage(runtime, "stored");
        return result;
    }
    internal bool StoreRoomGroup(PlacementRuntime runtime, IReadOnlyList<WorkroomStorage.RoomDrop> drops, long expected)
    {
        if (!Available(expected) || drops.Count == 0) return false;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var skipped = 0; var failed = 0;
        foreach (var drop in drops)
        {
            if (!drop.Unchanged) { failed++; continue; }
            if (drop.Item.Count != 1 || !WorkroomStorage.AcceptsIdentifier(drop.Item.Identifier)) { skipped++; continue; }
            ids.Add(drop.Id);
        }
        var published = ids.Count == 0 || runtime.Publish(State.Items.Select(record => ids.Contains(record.Id) ?
            WorkroomStorageState.Copy(record, "box", "") : record).ToList());
        try { driver.Storage.NotifyText(WorkroomStorage.Text("selected_result", published ? ids.Count : 0,
            skipped, failed + (published ? 0 : ids.Count), State.PendingRecords.Count)); }
        catch (Exception error) { runtime.Report("feedback", error); }
        return published && failed == 0;
    }
    internal bool Take(PlacementRuntime runtime, string id, bool inRoom, long expected)
    {
        var record = State.Find(id);
        if (!Available(expected) || record?.Place != "box" || record.Item.Count != 1) return false;
        if (inRoom)
        {
            var next = State.Items.Where(item => item.Id != id).ToList();
            if (!WorkroomStorageState.PlaceAll(next, new[] { WorkroomStorageState.Copy(record, "room", "") }))
            { NotifyStorage(runtime, "full"); return false; }
            var result = runtime.Publish(next); if (result) NotifyStorage(runtime, "taken"); return result;
        }
        var candidate = WorkroomItemCodec.Restore(record.Item);
        var delivered = false;
        try
        {
            if (!SessionCurrent || !ReferenceEquals(State.Find(id), record)) return false;
            var marker = WorkroomStorage.PlayerDeliverySlot(candidate.Root);
            if (marker == null) { NotifyStorage(runtime, "full"); return false; }
            delivered = driver.Storage.DeliverPlacement(runtime, record, candidate, marker, playerTarget: true);
            if (delivered) NotifyStorage(runtime, "taken");
            return delivered;
        }
        finally
        {
            if (!delivered && !candidate.Cleaned && !driver.Storage.PlacementOwnsCandidate(candidate))
                try { WorkroomItemCodec.Destroy(candidate); } catch (Exception error) { runtime.Report("cleanup", error); }
        }
    }
    internal void NotifyStorage(PlacementRuntime runtime, string key)
    { try { driver.Storage.NotifyFrom(driver.RoomAudio, key); } catch (Exception error) { runtime.Report("feedback", error); } }
}
