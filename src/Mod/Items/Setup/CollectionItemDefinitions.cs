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
    internal const string MaterialType = "MATERIAL";
    internal const string MaterialTag = "MATERIAL_TAG";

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
        item.EnableTag(MarkerTag, false);
        if (CollectionCatalog.IsBroken(id)) item.EnableTag(BrokenTag, false);
        RemoveMaterialClassification(item);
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
        // COMPAT_REV13_154: inspect the saved tag dictionaries without creating missing tags.
        if (item.state.dict.TryGetValue(BrokenTag, out var originalBrokenTag)) originalBrokenTag.Disable();
        item.modifiedState.dict[BrokenTag].Disable();
        RemoveMaterialClassification(item);
        ApplyHardware(item);
        UpdateText(item, definition);
        ApplyArtwork(item);
    }

    private static void RemoveMaterialClassification(GameItem item)
    {
        item.itemTypes.RemoveAll(type => type == MaterialType);
        RemoveMaterialTags(item.state);
        RemoveMaterialTags(item.modifiedState);
    }

    private static void RemoveMaterialTags(TagSystem tags)
    {
        tags.dict.Remove(MaterialType);
        tags.dict.Remove(MaterialTag);
        if (tags.dict.TryGetValue(GameItem.ITEM_TYPE_STRING, out var itemType) && itemType.valueString == MaterialTag)
            tags.dict.Remove(GameItem.ITEM_TYPE_STRING);
    }

    private static void ApplyHardware(GameItem item)
    {
        var identifier = Core.Clean(item.identifier);
        if (CollectionHardwareProfiles.TryComponent(identifier, out var profile))
        {
            AddHardwareType(item, ComponentNative.SuppliesType);
            EnableHardwareTag(item, profile.Kind == "gpu" ? ComponentCatalog.GpuTag : ComponentCatalog.CpuTag);
            EnableHardwareTag(item, ComponentCatalog.TierTags[profile.Tier - 1]);
        }
        else if (CollectionHardwareProfiles.IsDoctorBody(identifier))
        {
            AddHardwareType(item, "MACHINE");
            AddHardwareType(item, ComponentNative.SuppliesType);
            EnableHardwareTag(item, ServerRoomHardware.MarkerTag);
            EnableHardwareTag(item, "PCEXPANSION_MINING_BODY");
            EnableHardwareTag(item, ComponentCatalog.TierTags[4]);
        }
    }

    private static void AddHardwareType(GameItem item, string type)
    {
        EnableHardwareTag(item, type);
        if (!item.itemTypes.Contains(type)) item.itemTypes.Add(type);
    }

    private static void EnableHardwareTag(GameItem item, string tag)
    {
        // GameItem.EnableTag can rebuild modifiedState from state.
        item.state.EnableTag(tag);
        item.modifiedState.EnableTag(tag);
    }

    internal static void UpdateText(GameItem item, CollectionCatalog.Definition definition)
    {
        var key = TextKey(definition);
        var name = LanguageText.Get(key + ".name");
        item.identifierName = name;
        item.SetName(name);
        item.shortDescription = item.longDescription = SpecialHardwareText.CollectionDescription(Core.Clean(item.identifier), definition);
        item.flavorText = Flavor(definition);
    }

    internal static string Effect(CollectionCatalog.Definition definition)
    {
        var key = TextKey(definition);
        return LanguageText.Get(key + ".effect");
    }

    internal static string Flavor(CollectionCatalog.Definition definition)
    {
        var key = TextKey(definition);
        return LanguageText.Get(key + ".description");
    }

    private static string TextKey(CollectionCatalog.Definition definition) =>
        "collection." + definition.TypeId.Substring("pcrepair.collection.".Length);
}
