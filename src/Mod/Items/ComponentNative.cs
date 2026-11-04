using System;
using System.Reflection;

namespace PCExpansion;

// Classification and explicit changes to existing native items.
internal static class ComponentNative
{
    internal const string SuppliesType = "PCREPAIR_COMPUTER_SUPPLIES";
    private static readonly FieldInfo initiallyShown = typeof(ItemFeature).GetField("initiallyShown", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
        ?? throw new MissingFieldException(typeof(ItemFeature).FullName, "initiallyShown");

    internal static bool IsComponent(GameItem? item) => item != null && item.IsTag(ComponentCatalog.MarkerTag);

    internal static void SetFeatureInitiallyShown(ItemFeature feature) => initiallyShown.SetValue(feature, true);

    internal static int TierOf(GameItem? item)
    {
        if (item == null) return 0;
        for (var i = 0; i < ComponentCatalog.TierTags.Length; i++) if (item.IsTag(ComponentCatalog.TierTags[i])) return i + 1;
        return 0;
    }

    internal static void SetTradeProperties(GameItem item, bool highEnd, bool contraband)
    {
        HighEndPricing.Configure(item, highEnd);
        if (contraband)
        {
            item.SetGameItemType("CONTRABAND"); item.EnableTag("CONTRABAND_ITEM_TAG", false);
            item.EnableTag("CONTRABAND_LEVEL", false);
            item.ModifyTag("CONTRABAND_LEVEL", state => state.SetString("CONTRABAND_LEVEL_HIGH"), false);
        }
        else
        {
            item.RemoveGameItemType("CONTRABAND");
            foreach (var tag in new[] { "CONTRABAND_ITEM_TAG", "CONTRABAND_LEVEL", "CONTRABAND_LEVEL_NONE",
                "CONTRABAND_LEVEL_LOW", "CONTRABAND_LEVEL_MID", "CONTRABAND_LEVEL_HIGH", "CONTRABAND_LEVEL_CRITICAL" })
                item.DisableTag(tag, false);
            item.RemoveFeatureByCategory("contrabandMarkUp");
            item.RemoveItemFeatureByID("discountedHighContraband");
        }
    }
}
