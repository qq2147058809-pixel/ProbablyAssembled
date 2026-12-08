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

    internal static void Configure(GameItem item, bool highEnd) =>
        RefreshMarkup(item, highEnd, item.IsGameItemType(Identifier));

    private static void RefreshMarkup(GameItem item, bool highEnd, bool hasHighEndType)
    {
        if (hasHighEndType != highEnd || item.state.IsTag(Identifier) != highEnd)
        {
            if (highEnd) item.SetGameItemType(Identifier);
            else item.RemoveGameItemType(Identifier);
        }

        ItemFeature? markup = null;
        var features = item.itemFeatures;
        for (var i = features.Count - 1; i >= 0; i--)
        {
            var feature = features[i];
            if (feature.identifier == FeatureId || feature.category == FeatureId)
            {
                if (highEnd && markup == null) markup = feature;
                else features.RemoveAt(i);
            }
            else if (feature.category == "retailMarkUp" || feature.identifier == "retailMarkUp")
                features.RemoveAt(i);
        }
        if (!highEnd) return;

        var display = LanguageText.Get("item.feature.high_end_markup");
        var creating = markup == null;
        if (markup == null) markup = ItemFeatureList.Discount(MarkupPercent);
        else if (markup.identifier == FeatureId && markup.category == FeatureId &&
            markup.featureType == ItemFeature.FeatureType.Normale && markup.valueStage == ItemFeature.ValueStage.Market &&
            !markup.useCondition && !markup.isDisabled && markup.IsInitiallyShown() && markup.IsExposed() &&
            !markup.isExposable && !markup.isPublicHidden && markup.isFeatureMatch &&
            markup.GetActualValueModifier() == MarkupPercent && markup.GetFakeValueModifier() == MarkupPercent &&
            markup.GetBaseFakeDisplay() == display && markup.GetBaseRealDisplay() == display) return;

        markup.identifier = markup.category = FeatureId;
        markup.featureType = ItemFeature.FeatureType.Normale;
        markup.valueStage = ItemFeature.ValueStage.Market;
        markup.useCondition = markup.isDisabled = false;
        markup.isPublicHidden = markup.isExposable = false;
        ComponentNative.SetFeatureInitiallyShown(markup);
        markup.SetExposed(true);
        markup.isFeatureMatch = true;
        markup.SetValueModifier(MarkupPercent);
        markup.SetPreExposedValueMod(MarkupPercent, true);
        markup.SetPublicDisplay(display);
        markup.SetActualDisplay(display);
        if (creating) item.AddItemFeature(markup);
    }

    // 上秤可能重新添加零售词条；事后重套固定 20%。
    [HarmonyPatch(typeof(GameItem), nameof(GameItem.OnAddedToWeightedArea))]
    internal static class WeightedAreaPatch
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(GameItem __instance)
        {
            if (IsHighEnd(__instance)) RefreshMarkup(__instance, highEnd: true, hasHighEndType: true);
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
            RefreshMarkup(__instance, highEnd: true, hasHighEndType: true);
        }
    }

    // 议价前重套固定 20%。
    [HarmonyPatch(typeof(GameItem), nameof(GameItem.GetNegociatedValue))]
    internal static class NegotiatedValuePatch
    {
        private static void Prefix(GameItem __instance)
        {
            if (IsHighEnd(__instance)) RefreshMarkup(__instance, highEnd: true, hasHighEndType: true);
        }
    }
}
