#nullable disable
using System;
using System.IO;
using UnityEngine;

namespace PCExpansion;

// The shop key is an independent Mod UI button, never a native inventory item.
internal sealed class StoreEntryKey
{
    private readonly WorkroomDriver owner;
    private ShopEntrySurface surface;
    private ShopEntryButton button;
    private Sprite sprite;
    private Texture2D texture;
    private bool cleanupPending;
    internal StoreEntryKey(WorkroomDriver owner) => this.owner = owner;
    internal bool OwnsMousePress => button?.OwnsMousePress == true;
    internal bool CleanupPending => cleanupPending;

    internal void Build()
    {
        var context = owner.UiContext ?? throw new InvalidOperationException("店铺入口界面凭据缺失。");
        surface = new ShopEntrySurface(context, "PCExpansion.ShopKeyEntry");
        using var input = typeof(Core).Assembly.GetManifestResourceStream("PCExpansion.Assets.workroom_store_key.png")
            ?? throw new InvalidOperationException("工作间店内钥匙贴图缺失。");
        using var bytes = new MemoryStream();
        input.CopyTo(bytes);
        texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        if (!ImageConversion.LoadImage(texture, bytes.ToArray(), false) || texture.width != 128 || texture.height != 128)
            throw new InvalidOperationException("店内钥匙贴图必须为128×128透明PNG。");
        texture.filterMode = FilterMode.Point; texture.wrapMode = TextureWrapMode.Clamp; texture.anisoLevel = 0;
        var pixels = texture.GetPixels32();
        var minX = 128; var minY = 128; var maxX = -1; var maxY = -1;
        for (var y = 0; y < 128; y++)
            for (var x = 0; x < 128; x++)
            {
                if (pixels[y * 128 + x].a == 0) continue;
                minX = Math.Min(minX, x); minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y);
            }
        if (maxX < minX || maxY < minY) throw new InvalidOperationException("店内钥匙贴图全透明。");
        var width = maxX - minX + 1; var height = maxY - minY + 1;
        sprite = Sprite.Create(texture, new Rect(minX, minY, width, height), new Vector2(.5f, .5f), 100);
        sprite.name = "PCExpansion.WorkroomStoreKey";
        var visibleHeight = 48f * height / width;
        button = new ShopEntryButton(context, surface.Reference.transform, "key", sprite,
            new Rect(860f - 24, 380f - visibleHeight * .5f, 48, visibleHeight),
            LanguageText.Get("workroom.entry.tooltip"), owner.RequestEntry, () => owner.CanRequestEntry, surface.Hover);
        EnsureOverlay();
        surface.Root.SetActive(false);
    }

    internal void Update()
    {
        if (cleanupPending || surface == null || !UiElements.Alive(surface.Root)) return;
        var visible = owner.ShopEntryVisible && NativeUiHooks.Ready && Time.timeScale > 0;
        if (surface.Root.activeSelf != visible) surface.Root.SetActive(visible);
        surface.Configure(WorkroomNativeContext.StoreViewport());
        // Busy native item gestures gate commands, not the icon's visual button state.
        button.Update(!owner.BlocksNativeInput);
    }

    internal void EnsureOverlay()
    {
        if (surface == null || !UiElements.Alive(surface.Root)) return;
        surface.Configure(WorkroomNativeContext.StoreViewport());
    }

    internal void Reset()
    {
        cleanupPending = true;
        surface?.Dispose();
        surface = null; button = null;
        if (UiElements.Alive(sprite)) UnityEngine.Object.Destroy(sprite);
        sprite = null;
        if (UiElements.Alive(texture)) UnityEngine.Object.Destroy(texture);
        texture = null;
        cleanupPending = false;
    }
}
