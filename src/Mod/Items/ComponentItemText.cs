namespace PCExpansion;

// Language binding stays with the native item presentation, not the catalog.
internal static class ComponentItemText
{
    internal static string Name(ComponentCatalog.Item item)
    {
        var model = item.Owner.TierModels[item.Tier - 1];
        if (item.Owner.Tag == ComponentCatalog.HddTag)
            return LanguageText.Get(item.Broken ? "item.display.broken" : "item.display.intact",
                WorkroomComponentTemplates.Text("ssd"), model, item.Tier);
        return LanguageText.Get(item.Broken ? "item.display.broken" : "item.display.intact",
            LanguageText.Argument(item.Owner.NameKey), model, item.Tier);
    }

    internal static string Description(ComponentCatalog.Item item) => item.Owner.Tag == ComponentCatalog.HddTag
        ? WorkroomComponentTemplates.Text(item.Broken ? "ssd_broken_description" : "ssd_description")
        : LanguageText.Get("item.type." + item.Owner.Stem + (item.Broken ? ".broken" : ".intact"));

    internal static string Flavor(ComponentCatalog.Item item) => LanguageText.Get(
        "flavor." + item.Owner.Stem + ".t" + item.Tier + (item.Broken ? ".broken" : ".intact"));
}
