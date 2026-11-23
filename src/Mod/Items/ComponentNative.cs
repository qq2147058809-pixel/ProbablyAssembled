using System;
using System.Reflection;
using System.Linq;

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
        SetContraband(item, contraband);
    }

    // Refresh only this loaded item; retain saved value, identity, contents and high-end pricing.
    internal static void RemoveIneligibleContraband(GameItem item)
    {
        var spec = ComponentCatalog.Find(Core.Clean(item.identifier));
        if (spec == null || (!spec.Owner.IsCase && spec.Owner.Tag != ComponentCatalog.MotherboardTag && spec.Tier != 5)) return;
        if (!(item.IsGameItemType("CONTRABAND") || item.IsTag("CONTRABAND_ITEM_TAG") ||
            item.IsTag("CONTRABAND_LEVEL") || item.FindItemFeatureByCategory("contrabandMarkUp") != null)) return;
        bool eligible;
        if (item.IsTag(WorkroomMachineAssembly.Tag))
        {
            WorkroomMachineAssembly.ReadAssessed(item, out var assessment);
            eligible = assessment!.HighContraband;
        }
        else if (spec.Owner.IsCase)
        {
            var parts = WorkroomCrateContents.Read(item);
            eligible = !spec.Broken && parts.All(WorkroomComponentAssembly.Intact) &&
                parts.Any(part => ComponentCatalog.IsHighContrabandEligible(ComponentCatalog.Find(part.Identifier)!));
        }
        else
        {
            if (spec.Tier != 5) return;
            eligible = ComponentCatalog.IsHighContrabandEligible(spec);
        }
        if (!eligible) SetContraband(item, false);
    }

    private static void SetContraband(GameItem item, bool contraband)
    {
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
