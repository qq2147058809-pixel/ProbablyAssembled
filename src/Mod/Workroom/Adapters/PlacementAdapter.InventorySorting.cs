using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

internal sealed partial class PlacementAdapter
{
    internal static InventorySortItem SortFacts(WorkroomItemCodec.Snapshot item)
    {
        // Sorting classifies the root, including assembled hardware. Catalog
        // display-group eligibility intentionally excludes those same roots.
        var kind = WorkroomComponentTemplates.TryPart(item.Identifier, out _, out _, out _) ? InventorySortKind.Part :
            WorkroomStorageCatalog.CategoryFor(item.Identifier) is "cpu" or "motherboard" or "gpu" or "ram" or
                "ssd" or "psu" or "fan" or "cooler" or "case" ? InventorySortKind.Component : InventorySortKind.Other;
        return new InventorySortItem(kind, !WorkroomComponentAssembly.Intact(item),
            item.Footprint.Width, item.Footprint.Height, item.Footprint.Cells);
    }

    internal bool SortRoom(PlacementRuntime runtime, bool componentsFirst, long expectedEpoch, long expectedRevision)
    {
        if (!Available(expectedEpoch) || State.Revision != expectedRevision)
        { runtime.Feedback("changed"); return false; }
        // Equal category/size ties retain their order in their own direction,
        // so repeated sorting cannot swap identical broken items back and forth.
        var entries = State.RoomItems.Select(record => (Record: record, Facts: SortFacts(record.Item)))
            .OrderBy(entry => entry.Facts.Broken)
            .ThenBy(entry => entry.Facts.Broken ? -(entry.Record.Y + entry.Facts.Height - 1) : entry.Record.Y)
            .ThenBy(entry => entry.Facts.Broken ? -(entry.Record.X + entry.Facts.Width - 1) : entry.Record.X).ToArray();
        var records = entries.Select(entry => entry.Record).ToArray();
        var items = entries.Select(entry => entry.Facts).ToArray();
        if (!InventorySorting.TryPlan(items, WorkroomStorageState.Columns, WorkroomStorageState.Rows, componentsFirst, out var positions))
        { driver.Storage.NotifyText(LanguageText.Get("workroom.inventory.sort_full")); return false; }
        var moved = new Dictionary<string, WorkroomStorageState.Record>();
        for (var i = 0; i < records.Length; i++)
        {
            var record = records[i]; var position = positions[i];
            if (record.X == position.X && record.Y == position.Y) continue;
            var copy = WorkroomStorageState.Copy(record); copy.X = position.X; copy.Y = position.Y;
            moved.Add(record.Id, copy);
        }
        // Copy record headers only; the exact immutable item, stack, pose,
        // embedded contents and return origin survive the single publication.
        return moved.Count == 0 || runtime.Publish(State.Items.Select(record =>
            moved.TryGetValue(record.Id, out var replacement) ? replacement : record).ToList());
    }
}
