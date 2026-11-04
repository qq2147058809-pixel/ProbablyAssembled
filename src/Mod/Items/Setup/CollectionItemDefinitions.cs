using System;
using System.Collections.Generic;

namespace PCExpansion;

internal static class CollectionItemDefinitions
{
    internal static void ApplyArtwork(GameItem item)
    {
        // These are presentation fields only. Saved identity, tags, shape and machine capabilities stay intact.
        item.spritePath = Core.Clean(item.identifier);
        item.spriteAtlasPath = string.Empty;
        item.SetSpriteQuick(item.spriteAtlasPath, item.spritePath);
    }

    internal const string MarkerTag = "PCREPAIR_COLLECTION";
    internal const string BrokenTag = "PCREPAIR_COLLECTION_BROKEN";

    private static readonly ItemAttachment[] behavior = { new PassiveMaterialAttachment(), new CollectionPresentationAttachment() };
    internal static IEnumerable<ItemDefinition> All()
    {
        foreach (var definition in CollectionCatalog.All)
        {
            var model = definition;
            yield return Define(model.IntactId, model);
            if (model.BrokenId is { } broken) yield return Define(broken, model);
        }
    }
    private static ItemDefinition Define(string id, CollectionCatalog.Definition model) =>
        new(id, "common_electronic", (item, _) => Initialize(item, id, model), behavior);
    private static void Initialize(GameItem item, string id, CollectionCatalog.Definition model)
    {
        item.identifier = id; item.unitCount = 1; item.SetValue(0);
        item.SetShape(new GridShapeBuilder(model.Width, model.Height).SetDataFill(1).Build());
        item.RemoveAllGameItemType(); item.SetGameItemType("MATERIAL");
        item.EnableTag(MarkerTag, false);
        if (CollectionCatalog.IsBroken(id)) item.EnableTag(BrokenTag, false);
        ApplyHardware(item);
        ApplyArtwork(item);
        UpdateText(item, model);
    }

    internal static void ApplyRepaired(GameItem item)
    {
        if (item == null) throw new ArgumentNullException(nameof(item));
        var identifier = Core.Clean(item.identifier);
        var definition = CollectionCatalog.Find(identifier);
        if (definition == null || definition.BrokenId == null || identifier != definition.BrokenId ||
            !item.IsTag(MarkerTag) || !item.IsTag(BrokenTag))
            throw new InvalidOperationException("只能修复当前身份的破损收藏品。");
        // The caller restores a private candidate and commits its capture with material debit and ledger history.
        // Do not replace the item, shape, price, native identity, count, or unrelated saved tags.
        item.identifier = definition.IntactId;
        item.DisableTag(BrokenTag, false);
        ApplyHardware(item);
        UpdateText(item, definition);
        ApplyArtwork(item);
    }

    internal static void ApplyHardware(GameItem item)
    {
        if (CollectionHardwareProfiles.TryComponent(Core.Clean(item.identifier), out var profile))
        {
            item.RemoveAllGameItemType(); item.SetGameItemType("MATERIAL");
            item.SetGameItemType(ComponentNative.SuppliesType);
            item.EnableTag(profile.Kind == "gpu" ? ComponentCatalog.GpuTag : ComponentCatalog.CpuTag, false);
            item.EnableTag(ComponentCatalog.TierTags[profile.Tier - 1], false);
        }
        else if (CollectionHardwareProfiles.IsDoctorBody(Core.Clean(item.identifier)))
        {
            item.RemoveAllGameItemType(); item.SetGameItemType("MACHINE");
            item.SetGameItemType(ComponentNative.SuppliesType);
            item.EnableTag(ServerRoomHardware.MarkerTag, false);
            item.EnableTag("PCEXPANSION_MINING_BODY", false);
            item.EnableTag(ComponentCatalog.TierTags[4], false);
        }
    }

    internal static void UpdateText(GameItem item, CollectionCatalog.Definition definition)
    {
        const string prefix = "pcrepair.collection.";
        var key = "collection." + definition.TypeId.Substring(prefix.Length);
        var name = LanguageText.Get(key + ".name");
        item.identifierName = name;
        item.SetName(name);
        var effect = LanguageText.Get(key + ".effect");
        item.shortDescription = effect;
        item.longDescription = effect;
        item.flavorText = LanguageText.Get(key + ".description");
    }
}
