using System;
using System.Collections.Generic;

namespace PCExpansion.Logic.Workroom;

// Coordinates and masks are facts supplied by the custody adapter. No snapshot,
// JSON, native item or live list is retained by these algorithms.
internal static class Placement
{
    internal static bool Fits(bool[] occupied, int columns, int rows, int width, int height, byte[] cells, int x, int y)
    {
        if (width <= 0 || height <= 0 || cells == null || (long)width * height != cells.Length ||
            x < 0 || y < 0 || (long)x + width > columns || (long)y + height > rows) return false;
        for (var iy = 0; iy < height; iy++)
            for (var ix = 0; ix < width; ix++)
                if (cells[iy * width + ix] != 0 && occupied[(y + iy) * columns + x + ix]) return false;
        return true;
    }
    internal static void Fill(bool[] occupied, int columns, int width, int height, byte[] cells, int x, int y)
    {
        for (var iy = 0; iy < height; iy++)
            for (var ix = 0; ix < width; ix++)
                if (cells[iy * width + ix] != 0) occupied[(y + iy) * columns + x + ix] = true;
    }
    internal static bool Find(bool[] occupied, int columns, int rows, int width, int height, byte[] cells, out int x, out int y)
    {
        for (y = 0; y < rows; y++)
            for (x = 0; x < columns; x++)
                if (Fits(occupied, columns, rows, width, height, cells, x, y)) return true;
        x = y = -1; return false;
    }
    internal static bool Translate(int columns, int rows, int oldX, int oldY, int dx, int dy, out int x, out int y)
    {
        var nx = (long)oldX + dx; var ny = (long)oldY + dy;
        if (nx < 0 || ny < 0 || nx > columns || ny > rows) { x = y = -1; return false; }
        x = (int)nx; y = (int)ny; return true;
    }
}
