using System;
using System.Collections.Generic;

namespace PCExpansion;

// Entry geometry uses ordinary coordinates. Native pixels, transforms and font measurement stay in Mod.
internal static class EntryPresentation
{
    internal readonly struct Point
    {
        internal readonly float X, Y;
        internal Point(float x, float y) { X = x; Y = y; }
    }

    // Built once with the view. A fan from vertex zero would fill concave notches outside the object.
    internal static int[] Triangulate(IReadOnlyList<Point> contour)
    {
        if (contour.Count < 3) throw new ArgumentException("入口轮廓至少需要三个点。", nameof(contour));
        var remaining = new List<int>(contour.Count);
        var triangles = new List<int>((contour.Count - 2) * 3);
        float area = 0;
        for (var i = 0; i < contour.Count; i++)
        {
            remaining.Add(i);
            var next = contour[(i + 1) % contour.Count];
            area += contour[i].X * next.Y - next.X * contour[i].Y;
        }
        var direction = Math.Sign(area);
        if (direction == 0) throw new ArgumentException("入口轮廓面积为空。", nameof(contour));
        while (remaining.Count > 3)
        {
            var clipped = false;
            for (var i = 0; i < remaining.Count; i++)
            {
                var a = remaining[(i + remaining.Count - 1) % remaining.Count];
                var b = remaining[i];
                var c = remaining[(i + 1) % remaining.Count];
                if (Cross(contour[a], contour[b], contour[c]) * direction <= .0001f) continue;
                var occupied = false;
                foreach (var index in remaining)
                    if (index != a && index != b && index != c &&
                        Cross(contour[a], contour[b], contour[index]) * direction >= -.0001f &&
                        Cross(contour[b], contour[c], contour[index]) * direction >= -.0001f &&
                        Cross(contour[c], contour[a], contour[index]) * direction >= -.0001f)
                    { occupied = true; break; }
                if (occupied) continue;
                triangles.Add(a); triangles.Add(direction > 0 ? c : b); triangles.Add(direction > 0 ? b : c);
                remaining.RemoveAt(i); clipped = true; break;
            }
            if (!clipped) throw new ArgumentException("入口轮廓无法三角剖分。", nameof(contour));
        }
        triangles.Add(remaining[0]);
        triangles.Add(remaining[direction > 0 ? 2 : 1]);
        triangles.Add(remaining[direction > 0 ? 1 : 2]);
        return triangles.ToArray();
    }

    private static float Cross(Point a, Point b, Point c) =>
        (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);


    internal static Point TooltipPosition(float mouseX, float mouseY, float w, float h,
        float factor, float screenW, float screenH)
    {
        var gap = 16 * factor; var margin = 8 * factor;
        var x = mouseX + gap;
        if (x + w > screenW - margin) x = mouseX - gap - w;
        var top = mouseY - gap;
        if (top - h < margin) top = mouseY + gap + h;
        return new Point(Clamp(x, margin, screenW - margin - w),
            Clamp(top, h + margin, screenH - margin));
    }

    // Preserve Unity's Clamp order, including a viewport smaller than the requested surface.
    private static float Clamp(float value, float min, float max) =>
        value < min ? min : value > max ? max : value;

}
