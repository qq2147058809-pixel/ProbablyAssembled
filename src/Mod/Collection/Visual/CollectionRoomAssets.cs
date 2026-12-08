using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace PCExpansion;

/// <summary>View-owned scene assets. Decode once; never touch shared item/art caches.</summary>
internal sealed class CollectionRoomAssets : IDisposable
{
    private readonly Dictionary<string, Sprite> sprites = new(StringComparer.Ordinal);
    private readonly List<UnityEngine.Object> owned = new();

    // No loading in the constructor: the view must own us before any native allocation.
    internal CollectionRoomAssets() { }

    internal void Load()
    {
        foreach (var name in new[] { "collection_overview_background", "collection_closeup_background",
            "collection_case_base", "collection_case_glass", "collection_plaque", "collection_story_panel" }) Load(name, false);
        foreach (var definition in CollectionCatalog.All)
        {
            Load(DisplayName(definition.TypeId, false), true);
            if (definition.BrokenId != null) Load(DisplayName(definition.TypeId, true), true);
        }
    }

    internal Sprite Get(string name) => sprites[name];
    internal Sprite Display(string typeId, bool broken) => Get(DisplayName(typeId, broken));
    private static string DisplayName(string typeId, bool broken) => "collection_" +
        typeId.Substring("pcrepair.collection.".Length) + "_display_" + (broken ? "broken" : "intact");

    internal Sprite GallerySprite(string name)
    {
        if (!sprites.TryGetValue(name, out var sprite))
        {
            Load(name, false);
            sprite = Get(name);
        }
        return sprite;
    }

    private static byte[] ImageBytes(string name)
    {
        if (name.StartsWith("gallery_", StringComparison.Ordinal))
        {
            if (GalleryContent.TryImage(name + ".png", out var image)) return image;
            throw new InvalidOperationException("展室贴图缺失：" + name);
        }
        using var input = typeof(Core).Assembly.GetManifestResourceStream("PCExpansion.Assets." + name + ".png")
            ?? throw new InvalidOperationException("收藏室贴图缺失：" + name);
        using var bytes = new MemoryStream();
        input.CopyTo(bytes);
        return bytes.ToArray();
    }

    private void Load(string name, bool trim)
    {
        var image = ImageBytes(name);
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        owned.Add(texture);
        texture.name = "PCExpansion.CollectionScene." + name;
        if (!ImageConversion.LoadImage(texture, image, true))
            throw new InvalidOperationException("收藏室PNG解码失败：" + name);
        texture.filterMode = FilterMode.Point;
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.anisoLevel = 0;
        var bounds = new Rect(0, 0, texture.width, texture.height);
        if (trim)
        {
            // All display sheets are 256-square. Use their measured silhouette so a
            // horizontal card and a tall figurine both fit the same glass interior.
            if (texture.width != 256 || texture.height != 256)
                throw new InvalidOperationException("收藏展示图必须为256×256：" + name);
            bounds = DisplayBounds(name);
        }
        else if (name.StartsWith("gallery_exhibit_", StringComparison.Ordinal))
            bounds = GalleryContent.ExhibitBounds(name);
        else if (name is "gallery_sign_right" or "gallery_sign_left")
            bounds = new Rect(0, texture.height / 8, texture.width, texture.height * .75f);
        var sprite = Sprite.Create(texture, bounds, new Vector2(.5f, .5f), 100);
        if (!ReferenceEquals(sprite, null)) owned.Add(sprite);
        if (!UiElements.Alive(sprite)) throw new InvalidOperationException("收藏室Sprite创建失败：" + name);
        sprite.name = texture.name;
        UnityEngine.Object.DontDestroyOnLoad(texture);
        UnityEngine.Object.DontDestroyOnLoad(sprite);
        sprites.Add(name, sprite);
    }

    // Measured visible alpha bounds (>=16), without transparent padding.
    // Exact bounds let the view seat every silhouette on the shelf; no runtime pixel scans.
    private static Rect DisplayBounds(string name) => name switch
    {
        "collection_bridal_miku_display_intact" => new Rect(12, 12, 232, 115),
        "collection_miku_plush_display_intact" => new Rect(12, 12, 232, 197),
        "collection_sponsor_4070_display_intact" => new Rect(12, 12, 232, 106),
        "collection_tactical_690_display_intact" => new Rect(12, 12, 232, 90),
        "collection_tactical_690_display_broken" => new Rect(12, 12, 232, 89),
        "collection_e5_2666v3_display_intact" => new Rect(21, 12, 213, 232),
        "collection_luoxi_toolbox_display_intact" => new Rect(12, 12, 232, 161),
        "collection_jiang_bai_hat_display_intact" => new Rect(12, 12, 232, 148),
        "collection_ryzen_9800x3d_display_intact" => new Rect(16, 12, 224, 232),
        "collection_rtx6000_ada_display_intact" => new Rect(12, 12, 232, 131),
        "collection_doctor_machine_display_intact" => new Rect(12, 12, 232, 69),
        "collection_doctor_machine_display_broken" => new Rect(12, 12, 232, 72),
        "collection_blue_fish_display_intact" => new Rect(38, 12, 180, 232),
        "collection_limited_coin_display_intact" => new Rect(14, 12, 227, 232),
        "collection_golden_xiya_display_intact" => new Rect(59, 12, 137, 232),
        "collection_fish_ornament_display_intact" => new Rect(12, 12, 232, 218),
        "collection_seven_dreams_display_intact" => new Rect(51, 12, 153, 232),
        _ => throw new InvalidOperationException("收藏展示图边界未登记：" + name)
    };

    public void Dispose()
    {
        var cleanup = new OwnedUiCleanup();
        // Release sprites before textures, keeping every failed original for
        // the Driver's retry of this same view and this same asset instance.
        foreach (var resource in owned.OrderBy(value => value is Sprite ? 0 : 1).ToArray())
            cleanup.Run("collection.art." + resource.GetType().Name, () =>
            {
                if (OwnedUiCleanup.IsAlive(resource)) UnityEngine.Object.Destroy(resource);
                var index = owned.FindIndex(value => ReferenceEquals(value, resource));
                if (index >= 0) owned.RemoveAt(index);
                if (resource is Sprite)
                    foreach (var pair in sprites.ToArray())
                        if (ReferenceEquals(pair.Value, resource)) sprites.Remove(pair.Key);
            });
        cleanup.ThrowIfFailed();
    }
}
