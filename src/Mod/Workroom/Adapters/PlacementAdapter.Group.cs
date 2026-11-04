using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

internal sealed partial class PlacementAdapter
{
    internal bool CanMoveGroup(IReadOnlyList<WorkroomStorage.RoomDrop> items, int dx, int dy, long expected) =>
        !driver.Storage.Busy && CheckMove(items, dx, dy, expected, out _);
    internal bool MoveGroup(PlacementRuntime runtime, IReadOnlyList<WorkroomStorage.RoomDrop> items, int dx, int dy, long expected)
    {
        var failure = "recovery";
        if (!SessionCurrent || !CheckMove(items, dx, dy, expected, out failure))
        {
            try { driver.Storage.NotifyFrom(driver.RoomAudio, failure); } catch (Exception error) { runtime.Report("feedback", error); }
            return false;
        }
        if (dx == 0 && dy == 0) return true;
        var selected = items.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var next = State.Items.Select(record =>
        {
            if (!selected.TryGetValue(record.Id, out var drop)) return record;
            var copy = WorkroomStorageState.Copy(record);
            copy.X = drop.X + dx; copy.Y = drop.Y + dy;
            return copy;
        }).ToList();
        return runtime.Publish(next);
    }
    private bool CheckMove(IReadOnlyList<WorkroomStorage.RoomDrop> items, int dx, int dy, long expected, out string failure)
    {
        failure = "recovery";
        if (!Available(expected)) return false;
        failure = "source_changed";
        if (items == null || items.Count == 0) return false;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
            if (item == null || !item.Unchanged || !ids.Add(item.Id)) return false;
        failure = "invalid_position";
        var occupied = new bool[WorkroomStorageState.Columns * WorkroomStorageState.Rows];
        foreach (var record in State.RoomItems)
            if (!ids.Contains(record.Id) && !FillMove(occupied, record.Item.Footprint, record.X, record.Y)) return false;
        foreach (var item in items)
            if (!Placement.Translate(WorkroomStorageState.Columns, WorkroomStorageState.Rows, item.X, item.Y, dx, dy, out var x, out var y) ||
                !FillMove(occupied, item.Item.Footprint, x, y)) return false;
        return Available(expected);
    }
    private static bool FillMove(bool[] occupied, WorkroomItemCodec.Shape shape, int x, int y)
    {
        if (shape == null || !Placement.Fits(occupied, WorkroomStorageState.Columns, WorkroomStorageState.Rows,
            shape.Width, shape.Height, shape.Cells, x, y)) return false;
        Placement.Fill(occupied, WorkroomStorageState.Columns, shape.Width, shape.Height, shape.Cells, x, y);
        return true;
    }
}
