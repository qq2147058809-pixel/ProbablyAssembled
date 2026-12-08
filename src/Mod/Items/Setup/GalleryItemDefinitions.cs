using System.Collections.Generic;
using HarmonyLib;

namespace PCExpansion;

internal static class GalleryItemDefinitions
{
    internal const int BoxWidth = 4, BoxHeight = 2;
    internal const string MarkerTag = "PCREPAIR_GALLERY";
    internal const string ExhibitTag = "PCREPAIR_GALLERY_EXHIBIT";
    private static readonly ItemAttachment[] attachments =
        { new PassiveMaterialAttachment(), new PresentationAttachment() };

    // Registered in the host even when the optional art/gameplay package is disabled.
    internal static IEnumerable<ItemDefinition> All()
    {
        yield return new ItemDefinition(GalleryCatalog.BoxId, "common_electronic",
            (item, _) => Initialize(item, GalleryCatalog.BoxId, null), attachments);
        foreach (var model in GalleryCatalog.All)
            yield return new ItemDefinition(model.Id, "common_electronic",
                (item, _) => Initialize(item, model.Id, model), attachments);
    }

    private static void Initialize(GameItem item, string id, GalleryCatalog.Definition? model)
    {
        item.identifier = id;
        item.unitCount = 1;
        item.SetValue(model == null ? 8888 : 0);
        item.SetShape(new GridShapeBuilder(model?.Width ?? BoxWidth, model?.Height ?? BoxHeight).SetDataFill(1).Build());
        item.RemoveAllGameItemType();
        foreach (var tags in new[] { item.state, item.modifiedState })
        {
            tags.dict.Remove("MATERIAL");
            tags.dict.Remove("MATERIAL_TAG");
            tags.dict.Remove(GameItem.ITEM_TYPE_STRING);
        }
        item.SetGameItemType(MarkerTag);
        item.flavorText = "";
        if (model != null) item.EnableTag(ExhibitTag, false);
        Refresh(item, model);
    }

    internal static string Name(GalleryCatalog.Definition? model)
    {
        var name = LanguageText.Get("gallery." + (model?.Key ?? "blind_box") + ".name");
        return model == null ? name : model.Year + "-" + name;
    }

    internal static string Description(GalleryCatalog.Definition? model)
    {
        if (model != null)
            return LanguageText.Get("gallery." + model.Key + ".appearance") + "\n\n" + LanguageText.Get("gallery.exhibit.note");
        return GalleryContent.Enabled ? LanguageText.Get("gallery.blind_box.description") : LanguageText.Get("gallery.blind_box.disabled_description");
    }

    private static void Refresh(GameItem item, GalleryCatalog.Definition? model)
    {
        var name = Name(model);
        item.identifierName = name;
        item.SetName(name);
        item.shortDescription = item.longDescription = Description(model);
        item.spriteAtlasPath = "";
        item.spritePath = Core.Clean(item.identifier);
        item.SetSpriteQuick(item.spriteAtlasPath, item.spritePath);
    }

    [HarmonyPatch(typeof(TypeHelper), nameof(TypeHelper.GetTypeDisplayName), new[] { typeof(string) })]
    private static class CategoryName
    {
        private static bool Prefix(string __0, ref string __result)
        {
            if (__0 != MarkerTag) return true;
            __result = LanguageText.Get("workroom.storage.category.gallery");
            return false;
        }
    }

    private sealed class PresentationAttachment : ItemAttachment
    {
        internal override void Attach(GameItem item, bool rehydrating)
        {
            if (rehydrating) Refresh(item, GalleryCatalog.Find(Core.Clean(item.identifier)));
        }
    }
}