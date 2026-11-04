using System;

namespace PCExpansion;

// Pure geometry shared by Unity surface generation and native inventory sprite sizing.
internal static class RenderingGeometry
{
    internal const int WindowRadius = 8, ControlRadius = 4;

    [Flags]
    internal enum Corners
    {
        None = 0, TopLeft = 1, TopRight = 2, BottomRight = 4, BottomLeft = 8,
        Top = TopLeft | TopRight, Bottom = BottomLeft | BottomRight, All = Top | Bottom
    }

    // Native inventory cells occupy 16 UI pixels at reference PPU 100.
    internal static float PixelsPerUnit(int textureWidth, int gridWidth) => textureWidth / (gridWidth * .16f);

    // Texture-space coordinates start at the bottom left. The one-pixel outline
    // is the difference of two inset silhouettes, including their curved corners.
    internal static float Coverage(float x, float y, int size, int radius, Corners corners, bool outline)
    {
        var half = size * .5f;
        var corner = y >= half ? x < half ? Corners.TopLeft : Corners.TopRight :
            x < half ? Corners.BottomLeft : Corners.BottomRight;
        float distance;
        if ((corners & corner) != 0)
        {
            var dx = Math.Max(0, Math.Abs(x - half) - (half - radius));
            var dy = Math.Max(0, Math.Abs(y - half) - (half - radius));
            distance = radius - MathF.Sqrt(dx * dx + dy * dy);
        }
        else distance = Math.Min(Math.Min(x, size - x), Math.Min(y, size - y));
        var outer = Math.Clamp(distance + .5f, 0, 1);
        return outline ? outer - Math.Clamp(distance - .5f, 0, 1) : outer;
    }
}
