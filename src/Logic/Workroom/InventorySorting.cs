using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion.Logic.Workroom;

internal enum InventorySortKind { Other, Part, Component }
internal sealed class InventorySortItem
{
    internal readonly InventorySortKind Kind;
    internal readonly bool Broken;
    internal readonly int Width, Height;
    internal readonly byte[] Cells;
    internal InventorySortItem(InventorySortKind kind, bool broken, int width, int height, byte[] cells)
    { Kind = kind; Broken = broken; Width = width; Height = height; Cells = cells; }
}

// Only plans coordinates. A failed complete layout never exposes a partial move.
internal static class InventorySorting
{
    internal static bool TryPlan(IReadOnlyList<InventorySortItem> items, int columns, int rows,
        bool componentsFirst, out (int X, int Y)[] positions)
    {
        var order = Enumerable.Range(0, items.Count)
            .OrderBy(index => items[index].Broken)
            .ThenBy(index => items[index].Kind == InventorySortKind.Other ? 2 :
                (items[index].Kind == InventorySortKind.Component) == componentsFirst ? 0 : 1)
            .ThenBy(index => items[index].Cells.Count(cell => cell != 0));
        var occupied = new bool[columns * rows];
        var result = new (int X, int Y)[items.Count];
        var forwardCursor = 0; var reverseCursor = occupied.Length - 1;
        foreach (var index in order)
        {
            var item = items[index];
            var found = false;
            // The leading corner follows each group's reading direction:
            // top-left for intact items, bottom-right for broken items.
            var cursor = item.Broken ? reverseCursor : forwardCursor;
            var step = item.Broken ? -1 : 1;
            for (; cursor >= 0 && cursor < occupied.Length; cursor += step)
            {
                var x = cursor % columns - (item.Broken ? item.Width - 1 : 0);
                var y = cursor / columns - (item.Broken ? item.Height - 1 : 0);
                if (!Placement.Fits(occupied, columns, rows, item.Width, item.Height, item.Cells, x, y)) continue;
                Placement.Fill(occupied, columns, item.Width, item.Height, item.Cells, x, y);
                result[index] = (x, y);
                if (item.Broken) reverseCursor = cursor - 1; else forwardCursor = cursor + 1;
                found = true; break;
            }
            if (!found) { positions = Array.Empty<(int, int)>(); return false; }
        }
        positions = result; return true;
    }
}
