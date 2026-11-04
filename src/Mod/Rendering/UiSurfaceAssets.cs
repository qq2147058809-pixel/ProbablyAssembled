using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;

namespace PCExpansion;

// Shared only by Mod-owned views. The Driver releases these after all consuming
// views have retired; native item/perk/portrait sprites have a separate process lifetime.
internal static class UiSurfaceAssets
{
    private sealed class Surface
    {
        internal Texture2D? Texture;
        internal Sprite? Sprite;
        internal bool Ready;
    }

    private static readonly Dictionary<string, Surface> artwork = new(StringComparer.Ordinal);
    private static readonly Dictionary<(int Radius, RenderingGeometry.Corners Corners, bool Outline), Surface> rounded = new();

    internal static Sprite Artwork(string name)
    {
        if (!artwork.TryGetValue(name, out var surface))
        {
            surface = new Surface();
            artwork.Add(name, surface);
        }
        if (surface.Ready && UiElements.Alive(surface.Sprite!)) return surface.Sprite!;
        // A failed creation or destroyed sprite can leave a texture behind.
        // Do not overwrite either native reference until its cleanup succeeds.
        ReleaseSurface(surface);
        using var input = typeof(Core).Assembly.GetManifestResourceStream("PCExpansion.Assets." + name + ".png")
            ?? throw new InvalidOperationException("工作间贴图缺失：" + name);
        using var bytes = new MemoryStream();
        input.CopyTo(bytes);
        try
        {
            var texture = surface.Texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            texture.name = "PCExpansion." + name;
            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.anisoLevel = 0;
            if (!ImageConversion.LoadImage(texture, bytes.ToArray(), true))
                throw new InvalidOperationException("工作间PNG解码失败：" + name);
            UnityEngine.Object.DontDestroyOnLoad(texture);
            var sprite = surface.Sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
                new Vector2(.5f, .5f), 100);
            sprite.name = "PCExpansion." + name;
            UnityEngine.Object.DontDestroyOnLoad(sprite);
            surface.Ready = true;
            return sprite;
        }
        catch (Exception creationFailure)
        {
            try { ReleaseSurface(surface); }
            catch (Exception cleanupFailure)
            { throw new AggregateException("界面贴图创建失败，原资源仍待清理。", creationFailure, cleanupFailure); }
            throw;
        }
    }

    internal static void Fill(Image image, int radius = RenderingGeometry.ControlRadius,
        RenderingGeometry.Corners corners = RenderingGeometry.Corners.All)
    {
        image.sprite = GetRounded(radius, corners);
        image.type = Image.Type.Sliced;
    }

    internal static void Outline(Image image, int radius = RenderingGeometry.ControlRadius,
        RenderingGeometry.Corners corners = RenderingGeometry.Corners.All)
    {
        image.sprite = GetRounded(radius, corners, true);
        image.type = Image.Type.Sliced;
    }

    internal static Sprite GetRounded(int radius, RenderingGeometry.Corners corners = RenderingGeometry.Corners.All,
        bool outline = false)
    {
        if (radius is < 1 or > 16) throw new ArgumentOutOfRangeException(nameof(radius));
        var key = (radius, corners, outline);
        if (!rounded.TryGetValue(key, out var surface))
        {
            surface = new Surface();
            rounded.Add(key, surface);
        }
        if (surface.Ready && UiElements.Alive(surface.Sprite!)) return surface.Sprite!;
        ReleaseSurface(surface);
        var size = radius * 4;
        var pixels = new Color[size * size];
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
            pixels[y * size + x] = new Color(1, 1, 1,
                RenderingGeometry.Coverage(x + .5f, y + .5f, size, radius, corners, outline));
        try
        {
            var texture = surface.Texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            texture.name = radius <= RenderingGeometry.WindowRadius
                ? "PCExpansion.UiRound." + radius + "." + corners + (outline ? ".Outline" : ".Fill")
                : "PCExpansion.SkinRound." + radius + "." + outline;
            texture.filterMode = FilterMode.Bilinear;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.SetPixels(pixels);
            texture.Apply(false, true);
            var sprite = surface.Sprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(.5f, .5f),
                100, 0, SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
            sprite.name = texture.name;
            UnityEngine.Object.DontDestroyOnLoad(texture);
            UnityEngine.Object.DontDestroyOnLoad(sprite);
            surface.Ready = true;
            return sprite;
        }
        catch (Exception creationFailure)
        {
            try { ReleaseSurface(surface); }
            catch (Exception cleanupFailure)
            { throw new AggregateException("界面圆角创建失败，原资源仍待清理。", creationFailure, cleanupFailure); }
            throw;
        }
    }

    // All creation, glyph, material and destruction operations stay on Unity's
    // main thread, reached through view callbacks and the Driver's release boundary.
    internal static void Release()
    {
        var cleanup = new OwnedUiCleanup();
        foreach (var key in new List<string>(artwork.Keys))
            cleanup.Run("surface.artwork:" + key, () =>
            {
                ReleaseSurface(artwork[key]);
                artwork.Remove(key);
            });
        foreach (var key in new List<(int Radius, RenderingGeometry.Corners Corners, bool Outline)>(rounded.Keys))
            cleanup.Run("surface.round:" + key, () =>
            {
                ReleaseSurface(rounded[key]);
                rounded.Remove(key);
            });
        cleanup.ThrowIfFailed();
    }

    private static void ReleaseSurface(Surface surface)
    {
        surface.Ready = false;
        var cleanup = new OwnedUiCleanup();
        cleanup.Run("surface.sprite", () =>
        {
            if (OwnedUiCleanup.IsAlive(surface.Sprite)) UnityEngine.Object.Destroy(surface.Sprite);
            surface.Sprite = null;
        });
        cleanup.Run("surface.texture", () =>
        {
            if (OwnedUiCleanup.IsAlive(surface.Texture)) UnityEngine.Object.Destroy(surface.Texture);
            surface.Texture = null;
        });
        cleanup.ThrowIfFailed();
    }
}
