using System;
using PCExpansion.Logic.Workroom;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

internal sealed partial class WorkroomStorageState
{
    // Plan the entire batch against a private list before publishing any item.
    internal static bool PlaceAll(List<Record> next, IEnumerable<Record> outputs)
    {
        var occupied = Occupancy(next);
        // Place large footprints first so small pieces do not consume their only gap.
        foreach (var item in outputs.OrderByDescending(record => record.Item.Footprint.Width * record.Item.Footprint.Height))
        {
            var found = false;
            for (var y = 0; y < Rows && !found; y++)
                for (var x = 0; x < Columns && !found; x++)
                {
                    var shape = item.Item.Footprint;
                    if (!Placement.Fits(occupied, Columns, Rows, shape.Width, shape.Height, shape.Cells, x, y)) continue;
                    item.Place = "room"; item.Slot = ""; item.X = x; item.Y = y;
                    Placement.Fill(occupied, Columns, shape.Width, shape.Height, shape.Cells, x, y);
                    next.Add(item); found = true;
                }
            if (!found) return false;
        }
        return true;
    }

    internal static bool PlaceAt(List<Record> next, Record record, int x, int y)
    {
        if (!Placement.Fits(Occupancy(next), Columns, Rows, record.Item.Footprint.Width, record.Item.Footprint.Height, record.Item.Footprint.Cells, x, y)) return false;
        record.Place = "room"; record.Slot = ""; record.X = x; record.Y = y;
        next.Add(record); return true;
    }

    // One bit per actual occupied cell: bounding-box holes remain usable.
    private static bool[] Occupancy(IEnumerable<Record> items, string? excluding = null)
    {
        var occupied = new bool[Columns * Rows];
        foreach (var item in items)
            if (item.Place == "room" && item.Id != excluding) StorageDocumentCodec.Fill(occupied, item.Item.Footprint, item.X, item.Y);
        return occupied;
    }


}
