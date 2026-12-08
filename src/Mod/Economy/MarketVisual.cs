using System;
using System.Collections.Generic;
using HarmonyLib;

namespace PCExpansion;

internal static class MarketVisual
{
    internal const string SaleLabelFeatureId = "pcrepair.market_event_sale_label";

    internal static string? SaleLabel(GameItem item)
    {
        var computerCase = ComputerCase.IsCase(item);
        var assembled = computerCase || item.IsTag(WorkroomMachineAssembly.Tag);
        var spec = assembled ? null : ComponentCatalog.Find(Core.Clean(item.identifier));
        if (!assembled && spec?.Owner.Tag != ComponentCatalog.GpuTag && spec?.Owner.Tag != ComponentCatalog.RamTag) return null;
        var isCase = computerCase || assembled && ServerRoomHardware.IsHardware(item);
        var events = MarketEventCatalog.ReadConditions(isCase);
        if (!events.Ai && !events.Crypto) return null;
        var gpu = false;
        var ram = false;
        if (assembled)
        {
            var machine = WorkroomMachineFacts.Read(item);
            if (machine == null || machine.Value <= 0 || item.unitValue != machine.Value) return null;
            var parts = MarketQuoteRuntime.Parts(machine.Parts);
            if (MarketPricing.AddedAssemblyValue(parts, isCase, events) == 0) return null;
            foreach (var part in parts)
            {
                gpu |= part.Kind == MarketPricing.PartKind.Gpu;
                ram |= part.Kind == MarketPricing.PartKind.Ram;
            }
        }
        else
        {
            gpu = spec!.Owner.Tag == ComponentCatalog.GpuTag;
            ram = spec.Owner.Tag == ComponentCatalog.RamTag;
        }
        var labels = new List<string>(2);
        foreach (var label in MarketDisplay.Labels(events.Ai, events.Crypto, gpu, ram, assembled))
        {
            var name = LanguageText.Get(label.NameKey);
            if (!label.Assembled)
                labels.Add(LanguageText.Get("event.sale.loose", name, MarketPricing.BonusPercent));
            else
            {
                var parts = new List<string>(2);
                if (label.Gpu) parts.Add(LanguageText.Get("workroom.machine.gpu"));
                if (label.Ram) parts.Add(LanguageText.Get("workroom.machine.ram"));
                labels.Add(LanguageText.Get("event.sale.assembly", name, string.Join(" / ", parts), MarketPricing.BonusPercent));
            }
        }
        return labels.Count == 0 ? null : string.Join(" / ", labels);
    }

    private static void AddLabel(MarketQuoteRuntime.LabelScope scope, string label)
    {
        var feature = ItemFeatureList.Discount(0);
        scope.Feature = feature;
        feature.identifier = SaleLabelFeatureId;
        feature.category = SaleLabelFeatureId;
        feature.featureType = ItemFeature.FeatureType.Normale;
        feature.valueStage = ItemFeature.ValueStage.Market;
        ComponentNative.SetFeatureInitiallyShown(feature);
        feature.isPublicHidden = false;
        feature.isExposable = false;
        feature.SetExposed(false);
        feature.SetValueModifier(0);
        feature.SetPublicDisplay(label);
        feature.SetActualDisplay(label);
        scope.Item.AddItemFeature(feature);
    }

    [HarmonyPatch(typeof(CalendarEventElement), nameof(CalendarEventElement.SetEvent),
        new[] { typeof(StoreEvent), typeof(bool) })]
    internal static class CalendarPresentationPatch
    {
        private static void Postfix(CalendarEventElement __instance, StoreEvent storeEvent)
        {
            try
            {
                var key = MarketEventCatalog.PresentationKey(storeEvent.identifier);
                if (key == null || __instance.eventTMP == null) return;
                var saved = string.IsNullOrEmpty(storeEvent.displayName) ? storeEvent.newsName : storeEvent.displayName;
                var rendered = __instance.eventTMP.text;
                var projected = MarketDisplay.CalendarName(rendered, saved, LanguageText.Get(key + "name"));
                if (projected != rendered) __instance.eventTMP.text = projected;
            }
            catch (Exception error) { MarketEventCatalog.Report(error); }
        }
    }

    [HarmonyPatch(typeof(NewsUIElement), nameof(NewsUIElement.PopulateUI), new[] { typeof(StoreEvent) })]
    internal static class NewsPresentationPatch
    {
        private static void Postfix(NewsUIElement __instance, StoreEvent storeEvent)
        {
            try
            {
                var key = MarketEventCatalog.PresentationKey(storeEvent.identifier);
                if (key == null) return;
                if (__instance.title != null) __instance.title.text = LanguageText.Get(key + "news");
                if (__instance.textContent != null && !string.IsNullOrEmpty(storeEvent.newsDescription))
                {
                    var rendered = __instance.textContent.text;
                    var projected = MarketDisplay.NewsDescription(rendered,
                        storeEvent.newsDescription, LanguageText.Get(key + "description"));
                    if (projected != rendered) __instance.textContent.text = projected;
                }
            }
            catch (Exception error) { MarketEventCatalog.Report(error); }
        }
    }

    [HarmonyPatch(typeof(StoreEvent), nameof(StoreEvent.GetEventPriceEffect), new Type[] { })]
    internal static class CalendarEffectPatch
    {
        private static void Postfix(StoreEvent __instance, ref string __result)
        {
            var key = MarketEventCatalog.PresentationKey(__instance.identifier);
            if (key != null) __result = LanguageText.Get(key + "effect");
        }
    }

    // The sheet enumerates native Market-stage features. Add a zero modifier
    // for this row only; its finalizer removes the exact feature it created.
    [HarmonyPatch(typeof(NegociationUIManager), "BuildExpandedRow",
        new[] { typeof(GameItem), typeof(string), typeof(bool), typeof(Func<string>) })]
    internal static class SaleLabelPatch
    {
        private static void Prefix(GameItem item, out MarketQuoteRuntime.LabelScope? __state)
        {
            __state = null;
            var runtime = WorkroomDriver.Current?.MarketQuotes;
            if (runtime == null) return;
            try
            {
                var text = SaleLabel(item);
                if (text == null) return;
                __state = runtime.BeginLabel(item);
                AddLabel(__state, text);
            }
            catch (Exception error) { MarketEventCatalog.Report(error); }
        }
        private static Exception? Finalizer(MarketQuoteRuntime.LabelScope? __state, Exception? __exception)
        {
            try { if (__state != null) __state.Owner.FinishLabel(__state); }
            catch (Exception error)
            {
                MarketEventCatalog.Report(error);
                OperationNotices.Feedback(() => OperationNotices.Show(LanguageText.Get("market.sale_label.cleanup_failed")));
            }
            return __exception;
        }
    }

    [HarmonyPatch(typeof(ItemFeature), nameof(ItemFeature.GetPublicDisplay), new Type[] { })]
    internal static class SaleFeatureDisplayPatch
    {
        private static bool Prefix(ItemFeature __instance, ref string __result)
        {
            if (__instance.identifier != SaleLabelFeatureId) return true;
            __result = "-" + __instance.GetBaseFakeDisplay();
            return false;
        }
    }
}
