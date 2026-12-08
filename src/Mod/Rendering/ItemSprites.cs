using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace PCExpansion;

internal static class ItemSprites
{
    private static readonly Dictionary<string, Sprite> cache = new(StringComparer.Ordinal);
    // Native inventory cells occupy 16 UI pixels at reference PPU 100.
    // Native sprites are borrowed by game items, perks and portraits, so their resources live for the process.
#if FORMAL_R04
    private static readonly Dictionary<string, Vector2> portraitSizes = new(StringComparer.Ordinal), portraitPivots = new(StringComparer.Ordinal);
    internal static void SetPortraitReference(string? rawKey, Sprite reference)
    {
        var key = Core.Clean(rawKey); var rect = reference.rect;
        if (!TryArtwork(key, out _, out _) || reference.pixelsPerUnit <= 0 || rect.width <= 0 || rect.height <= 0) return;
        var size = new Vector2(rect.width / reference.pixelsPerUnit, rect.height / reference.pixelsPerUnit);
        var pivot = new Vector2(reference.pivot.x / rect.width, reference.pivot.y / rect.height);
        if (portraitSizes.TryGetValue(key, out var oldSize) && oldSize == size && portraitPivots[key] == pivot) return;
        portraitSizes[key] = size; portraitPivots[key] = pivot;
        // Already borrowed sprites remain valid; only subsequent lookups use the new reference.
        cache.Remove(key);
    }
#endif
    internal static bool IsSpriteKey(string? name) => name != null &&
        (ComponentCatalog.Find(name) != null || WorkroomComponentParts.IsSpriteKey(name) || cache.ContainsKey(name)
#if FORMAL_R04
         || name is "perk_efficient_recycling" or "perk_computer_apprentice" or "perk_crypto_expert"
         || GalleryCatalog.IsItem(name) || ServerRoomMachine.TryDefinition(name, out _) || TryArtwork(name, out _, out _)
#endif
        );
    internal static void ForgetPlatform(IEnumerable<string> identifiers)
    {
        foreach (var id in identifiers) cache.Remove(id);
    }

    internal static Sprite? Get(string? name)
    {
        if (name == null) return null;
        if (cache.TryGetValue(name, out var existing) && existing != null) return existing;
        if (ComponentItemText.TryCustomCore(name, out _, out var coreArtwork)) return Read(name, coreArtwork, 1);
        if (WorkroomComponentParts.IsSpriteKey(name)) return WorkroomComponentParts.Sprite(name);
        if (ComponentCatalog.Find(name) is { } whole)
            return Read(name, ComponentItemText.StateAsset(whole.Model.AssetName, whole.Broken), whole.Owner.Width,
                whole.Model.Platform != null);
#if FORMAL_R04
        if (name is "perk_efficient_recycling" or "perk_computer_apprentice" or "perk_crypto_expert") return Read(name, name, 1);
        if (ServerRoomMachine.TryDefinition(name, out var dedicated))
            return Read(name, ServerRoomHardware.ArtworkName(dedicated), ServerRoomHardware.GridWidth);
        if (GalleryCatalog.IsItem(name))
        {
            var model = GalleryCatalog.Find(name);
            var asset = "gallery_" + (model?.Key ?? "blind_box");
            var galleryWidth = model?.Width ?? GalleryItemDefinitions.BoxWidth;
            if (GalleryContent.TryImage(asset + ".png", out var image))
                return Read(name, asset, galleryWidth, suppliedImage: image);
            // The optional image pack is absent. Keep the saved item's native footprint and grab point.
            var dormantArt = model?.Height switch
            {
                3 => "collection_blue_fish_item_intact",
                4 when galleryWidth == 2 => "collection_bridal_miku_item_intact",
                _ => "collection_ryzen_9800x3d_item_intact"
            };
            return Read(name, dormantArt, galleryWidth);
        }
        if (TryInventoryArtwork(name, out var artwork, out var width, out var platform))
            return Read(name, artwork, width, platform);
#endif
        return null;
    }
    internal static Sprite StartingMerchantIcon() => Read(StartingMerchant.IconKey, StartingMerchant.IconKey, 1);

    // A page illustration uses a fixed UI rectangle. Keep its PPU and cache entry
    // separate from the inventory sprite for the same embedded artwork.
    internal static Sprite HandbookArtwork(string artwork) => Read("handbook/" + artwork, artwork, 2);

    internal static Sprite? PartArtwork(string artwork, int width)
    {
        if (typeof(ItemSprites).Assembly.GetManifestResourceInfo("PCExpansion.Assets." + artwork + ".png") == null) return null;
        return Read(artwork, artwork, width);
    }
    private static Sprite Read(string key, string artwork, int gridWidth, bool platform = false, byte[]? suppliedImage = null)
    {
        if (cache.TryGetValue(key, out var existing) && existing != null) return existing;
        byte[] image;
        if (suppliedImage != null) image = suppliedImage;
        else if (platform) image = AmdPlatformContent.Active!.Artwork(artwork);
        else
        {
            using var stream = typeof(ItemSprites).Assembly.GetManifestResourceStream("PCExpansion.Assets." + artwork + ".png")
                ?? throw new InvalidOperationException("缺少现行物品图片：" + artwork);
            using var data = new MemoryStream(); stream.CopyTo(data); image = data.ToArray();
        }
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false)
        { name = key + "_texture", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, anisoLevel = 0 };
        Sprite? result = null;
        try
        {
            if (!ImageConversion.LoadImage(texture, image, false)) throw new InvalidOperationException("图片解码失败：" + artwork);
            var bounds = new Rect(0, 0, texture.width, texture.height);
            var pivot = new Vector2(.5f, .5f);
            var pixelsPerUnit = RenderingGeometry.PixelsPerUnit(texture.width, gridWidth);
#if FORMAL_R04
            // Both the supplied box and the square fallback occupy the same 4 by 2 grid.
            if (key == GalleryCatalog.BoxId)
                bounds = new Rect(0, texture.height / 4, texture.width, texture.height / 2);
            if (key is "perk_efficient_recycling" or "perk_computer_apprentice" or "perk_crypto_expert" or StartingMerchant.IconKey) pixelsPerUnit = 100;
            if (portraitSizes.TryGetValue(key, out var size)) pixelsPerUnit = Math.Max(texture.width / size.x, texture.height / size.y);
            if (portraitPivots.TryGetValue(key, out var storedPivot)) pivot = storedPivot;
            var portraitRole = key switch
            {
                AssemblerClients.LowerSpriteKey => PortraitLayout.Role.LowerAssembler,
                UpperBuyerClients.SpriteKey => PortraitLayout.Role.UpperBuyer,
                AssemblerClients.PhoneSpriteKey => PortraitLayout.Role.PhoneAssembler,
                CollectionShops.MerchantSpriteKey => PortraitLayout.Role.CollectionMerchant,
                _ => PortraitLayout.Role.None
            };
            var portrait = PortraitLayout.Adjust(portraitRole, pixelsPerUnit, pivot.x, pivot.y);
            pixelsPerUnit = portrait.PixelsPerUnit;
            pivot = new Vector2(portrait.PivotX, portrait.PivotY);
#endif
            result = Sprite.Create(texture, bounds, pivot, pixelsPerUnit);
            result.name = key;
            UnityEngine.Object.DontDestroyOnLoad(texture); UnityEngine.Object.DontDestroyOnLoad(result);
            cache[key] = result;
            return result;
        }
        catch
        {
            if (result != null) UnityEngine.Object.Destroy(result);
            UnityEngine.Object.Destroy(texture);
            throw;
        }
    }

    internal static string CollectionArtworkName(string identifier)
    {
        var definition = CollectionCatalog.Find(identifier)
            ?? throw new ArgumentOutOfRangeException(nameof(identifier), identifier, "未知的收藏品贴图。");
        return CollectionPresentation.ArtworkName(definition.TypeId, CollectionCatalog.IsBroken(identifier));
    }

    // Shared sprite owner consumes the resource key and physical grid width.
    internal static bool TryArtwork(string identifier, out string resource, out int width) =>
        TryInventoryArtwork(identifier, out resource, out width, out _);

    internal static bool TryInventoryArtwork(string identifier, out string resource, out int width, out bool platform)
    {
        platform = false;
        if (ComponentCatalog.AmdEnabled && ProductionCatalog.CpuForDie(identifier)?.Platform is { } part)
        { resource = "unlidded_cpu_amd_" + part.Key; width = 2; platform = true; return true; }
        var definition = CollectionCatalog.Find(identifier);
        if (definition != null)
        {
            resource = CollectionPresentation.ArtworkName(definition.TypeId, CollectionCatalog.IsBroken(identifier));
            width = definition.Width;
            return true;
        }
        (resource, width) = identifier switch
        {
            ProductionCycleMachine.MillId => ("parts_mill_idle", 3),
            ProductionCycleMachine.PackagerId => ("chip_packager_idle", 3),
            "pcrepair.case_former" => ("case_former_idle", 3),
            "pcrepair.component_scanner" => ("component_scanner_idle", 3),
            PortableLaptop.Id => ("server_laptop", 3),
            ProductionMaterialCrate.Id => ("material_supply_crate", 3),
            ServerRoomMiningModel.ArrayCoprocessor => ("array_coprocessor", 2),
            ProductionCatalog.GpuDie => ("gpu_die", 1),
            ProductionCatalog.SsdControllerDie => ("ssd_controller_die", 1),
            ProductionCatalog.MemoryDie => ("memory_die", 1),
            "pcrepair.unlidded_cpu_t1" => ("unlidded_cpu_t1", 2),
            "pcrepair.unlidded_cpu_t2" or "pcrepair.unlidded_cpu_t3" or "pcrepair.unlidded_cpu_t4" => ("unlidded_cpu_t2_t4", 2),
            "pcrepair.unlidded_cpu_t5" => ("unlidded_cpu_t5", 2),
            BatchServiceMachine.Id => ("batch_service_tool_idle", 4),
            BatchServiceMachine.DeepModuleId => ("deep_disassembly_module", 2),
            NpcItemDefinitions.ContactCardId or NpcItemDefinitions.ContactCardSpriteKey => ("contact_card_0504", 2),
            MysteriousContactCard.Id or MysteriousContactCard.SpriteKey => ("contact_card_27571", 1),
            NpcItemDefinitions.ComputerSignId or NpcItemDefinitions.ComputerSignSpriteKey => ("computer_sign", 2),
            HandbookIds.Assembly => ("handbook_cover_a", 2),
            HandbookIds.Server => ("handbook_cover_b", 2),
            HandbookIds.Machine => ("handbook_cover_c", 2),
            SeizureBoxes.LargeId or SeizureBoxes.LargeSpriteKey => ("security_seizure_large", 10),
            SeizureBoxes.SmallId or SeizureBoxes.SmallSpriteKey => ("security_seizure_small", 5),
            AssemblerClients.LowerSpriteKey => ("lower_assembler", 18),
            AssemblerClients.PhoneSpriteKey => ("phone_assembler", 18),
            UpperBuyerClients.SpriteKey => ("upper_computer_buyer", 18),
            SecurityMerchantClients.SpriteKey => ("jiang_bai", 18),
            CollectionShops.MerchantSpriteKey => ("collection_merchant", 18),
            _ => ("", 0)
        };
        return width != 0;
    }
}
