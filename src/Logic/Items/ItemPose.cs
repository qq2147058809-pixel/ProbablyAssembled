using System;

namespace PCExpansion;

// Matches native GridShape orientation and global-cell rotation without changing the input.
internal static class ItemPose
{
    internal static int Turn(int orientation, bool clockwise)
    {
        if (orientation < 0 || orientation > 3) throw new InvalidOperationException("物品方向无效。");
        return (orientation + (clockwise ? 3 : 1)) % 4;
    }

    internal static (int Width, int Height, byte[] Cells) Rotate(int width, int height, byte[] cells, bool clockwise)
    {
        if (width <= 0 || height <= 0 || (long)width * height > 65536 ||
            cells == null || cells.Length != (long)width * height)
            throw new InvalidOperationException("物品占格无效。");
        var result = (Width: height, Height: width, Cells: new byte[cells.Length]);
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var nextX = clockwise ? height - 1 - y : y;
                var nextY = clockwise ? x : width - 1 - x;
                result.Cells[nextY * result.Width + nextX] = cells[y * width + x];
            }
        return result;
    }
}
