using System;
using System.Collections.Generic;
using UnityEngine;

namespace PCExpansion;

/// <summary>缓存浏览器圆角和导航图标；图标不依赖字体，不增加整页贴图。</summary>
internal static class ServerRoomBrowserArt
{
    internal enum Icon { Back, Forward, Refresh, Home, Address, ChevronDown, Theme }
    private static readonly Sprite?[] icons = new Sprite?[7];
    private static readonly Texture2D?[] textures = new Texture2D?[7];

    internal static Sprite GetIcon(Icon icon)
    {
        var index = (int)icon;
        if (index < 0 || index >= icons.Length) throw new ArgumentOutOfRangeException(nameof(icon));
        if (UiElements.Alive(icons[index])) return icons[index]!;
        // A failed creation may still own native resources; release those before replacing them.
        ReleaseAt(index);
        const int size = 32;
        var lines = new List<(float x1, float y1, float x2, float y2)>();
        void Line(float x1, float y1, float x2, float y2) => lines.Add((x1, y1, x2, y2));
        switch (icon)
        {
            case Icon.Back:
            case Icon.Forward:
                var flip = icon == Icon.Forward;
                float X(float x) => flip ? size - x : x;
                Line(X(24), 16, X(8), 16); Line(X(15), 9, X(8), 16); Line(X(8), 16, X(15), 23);
                break;
            case Icon.Home:
                Line(5, 15, 16, 6); Line(16, 6, 27, 15);
                Line(8, 14, 8, 26); Line(8, 26, 24, 26); Line(24, 26, 24, 14);
                Line(13, 26, 13, 19); Line(13, 19, 19, 19); Line(19, 19, 19, 26);
                break;
            case Icon.ChevronDown:
                Line(9, 12, 16, 19); Line(16, 19, 23, 12);
                break;
            case Icon.Theme:
                // Half-shaded disc reads as appearance without relying on font glyphs.
                for (var angle = 0; angle < 360; angle += 15)
                {
                    var a = angle * MathF.PI / 180; var b = (angle + 15) * MathF.PI / 180;
                    Line(16 + 10 * MathF.Cos(a), 16 + 10 * MathF.Sin(a), 16 + 10 * MathF.Cos(b), 16 + 10 * MathF.Sin(b));
                }
                Line(16, 6, 16, 26);
                for (var x = 18; x <= 24; x += 2)
                {
                    var half = MathF.Sqrt(100 - (x - 16) * (x - 16));
                    Line(x, 16 - half, x, 16 + half);
                }
                break;
            default:
                var start = icon == Icon.Refresh ? 45 : 0;
                var end = icon == Icon.Refresh ? 315 : 360;
                for (var angle = start; angle < end; angle += 15)
                {
                    var a = angle * MathF.PI / 180; var b = Math.Min(angle + 15, end) * MathF.PI / 180;
                    Line(16 + 10 * MathF.Cos(a), 16 + 10 * MathF.Sin(a), 16 + 10 * MathF.Cos(b), 16 + 10 * MathF.Sin(b));
                }
                if (icon == Icon.Refresh) { Line(23, 9, 17, 9); Line(23, 9, 23, 3); }
                else { Line(6, 16, 26, 16); Line(16, 6, 16, 26); }
                break;
        }
        var pixels = new Color[size * size];
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var alpha = 0f;
            foreach (var line in lines)
            {
                var dx = line.x2 - line.x1; var dy = line.y2 - line.y1;
                var t = Math.Clamp(((x + .5f - line.x1) * dx + (y + .5f - line.y1) * dy) / (dx * dx + dy * dy), 0, 1);
                var px = x + .5f - line.x1 - t * dx; var py = y + .5f - line.y1 - t * dy;
                alpha = Math.Max(alpha, Math.Clamp(2f - MathF.Sqrt(px * px + py * py), 0, 1));
            }
            pixels[(size - 1 - y) * size + x] = new Color(1, 1, 1, alpha);
        }
        return ServerRoomIconAssets.Create(pixels, size, "PCExpansion.WebIcon." + icon, FilterMode.Bilinear,
            icons, textures, index, () => ReleaseAt(index));
    }


    // All consumers share this bounded cache. The Driver calls Release only
    // after every view has actually released its original roots.
    internal static void Release()
    {
        var cleanup = new OwnedUiCleanup();
        for (var i = 0; i < icons.Length; i++)
        {
            var index = i;
            cleanup.Run("browser-icon." + index, () => ReleaseAt(index));
        }
        cleanup.ThrowIfFailed();
    }

    private static void ReleaseAt(int index)
    {
        var cleanup = new OwnedUiCleanup();
        cleanup.Run("browser-icon.sprite", () =>
        {
            if (OwnedUiCleanup.IsAlive(icons[index])) UnityEngine.Object.Destroy(icons[index]);
            icons[index] = null;
        });
        cleanup.Run("browser-icon.texture", () =>
        {
            if (OwnedUiCleanup.IsAlive(textures[index])) UnityEngine.Object.Destroy(textures[index]);
            textures[index] = null;
        });
        cleanup.ThrowIfFailed();
    }
}

// Both bounded icon caches retain partially created native references until
// cleanup succeeds. Creation/cleanup failure is propagated, never hidden.
internal static class ServerRoomIconAssets
{
    internal static Sprite Create(Color[] pixels, int size, string name, FilterMode filter,
        Sprite?[] sprites, Texture2D?[] textures, int index, Action release)
    {
        var texture = textures[index] = new Texture2D(size, size, TextureFormat.RGBA32, false);
        try
        {
            texture.name = name; texture.filterMode = filter; texture.wrapMode = TextureWrapMode.Clamp;
            texture.SetPixels(pixels); texture.Apply(false, true);
            var sprite = sprites[index] = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(.5f, .5f),
                100, 0, SpriteMeshType.FullRect, Vector4.zero);
            sprite.name = name;
            UnityEngine.Object.DontDestroyOnLoad(texture); UnityEngine.Object.DontDestroyOnLoad(sprite);
            return sprite;
        }
        catch
        {
            release();
            throw;
        }
    }
}
