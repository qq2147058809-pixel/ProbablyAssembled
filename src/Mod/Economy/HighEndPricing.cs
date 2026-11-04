using HarmonyLib;

namespace PCExpansion;

/// <summary>One native Market-stage high-end feature; base value and contraband remain owned by their existing modules.</summary>
internal static class HighEndPricing
{
    internal const string Identifier = "PCREPAIR_HIGH_END_PARTS";
    internal const string FeatureId = "pcrepair.high_end_markup";
    internal const int MarkupPercent = 20;

    internal static bool IsHighEnd(GameItem item) =>
        item != null && item.IsGameItemType(Identifier) &&
        (ComponentCatalog.Find(Core.Clean(item.identifier)) != null || ComputerCase.IsCase(item));

    internal static void Configure(GameItem item, bool highEnd)
    {
        RemoveRetailMarkup(item);
        if (highEnd)
        {
            item.SetGameItemType(Identifier);
            ApplyMarkup(item);
        }
        else
        {
            item.RemoveGameItemType(Identifier);
            item.RemoveItemFeatureByID(FeatureId);
        }
    }

    internal static void EnsureMarkup(GameItem item)
    {
        RemoveRetailMarkup(item);
        if (!IsHighEnd(item)) return;
        item.SetGameItemType(Identifier);
        ApplyMarkup(item);
    }

    private static void RemoveRetailMarkup(GameItem item)
    {
        item.RemoveFeatureByCategory("retailMarkUp");
        item.RemoveItemFeatureByID("retailMarkUp");
    }

    private static void ApplyMarkup(GameItem item)
    {
        var feature = item.FindItemFeatureByID(FeatureId);
        if (feature == null)
        {
            feature = ItemFeatureList.Discount(MarkupPercent);
            ComponentNative.SetFeatureInitiallyShown(feature);
            feature.identifier = FeatureId;
            feature.category = FeatureId;
            item.AddItemFeature(feature);
        }
        feature.featureType = ItemFeature.FeatureType.Normale;
        feature.valueStage = ItemFeature.ValueStage.Market;
        feature.isPublicHidden = false;
        feature.isExposable = false;
        feature.SetExposed(true);
        feature.SetValueModifier(MarkupPercent);
        var display = LanguageText.Get("item.feature.high_end_markup");
        feature.SetPublicDisplay(display);
        feature.SetActualDisplay(display);
    }

    // 上秤可能重新添加零售词条；事后重套固定 20%。
    [HarmonyPatch(typeof(GameItem), nameof(GameItem.OnAddedToWeightedArea))]
    internal static class WeightedAreaPatch
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(GameItem __instance)
        {
            if (IsHighEnd(__instance)) EnsureMarkup(__instance);
        }
    }

    // 估价前关闭 useRetailMarkup/forceMarkup：原版即使没有 retailMarkUp 词条，也会在
    // 这两个开关打开时隐式补零售倍率，固定 20% 必须同时关闭该路径。
    [HarmonyPatch(typeof(GameItem), nameof(GameItem.GetCurrentValue), new[] { typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(long) })]
    internal static class CurrentValuePatch
    {
        private static void Prefix(GameItem __instance, ref bool useRetailMarkup, ref bool forceMarkup)
        {
            if (!IsHighEnd(__instance)) return;
            useRetailMarkup = false;
            forceMarkup = false;
            EnsureMarkup(__instance);
        }
    }

    // 议价前重套固定 20%。
    [HarmonyPatch(typeof(GameItem), nameof(GameItem.GetNegociatedValue))]
    internal static class NegotiatedValuePatch
    {
        private static void Prefix(GameItem __instance)
        {
            if (IsHighEnd(__instance)) EnsureMarkup(__instance);
        }
    }
}
