using System;
using System.Collections.Generic;
using HarmonyLib;

namespace PCExpansion;

internal static class MarketQuoteHooks
{
    private static void Enter(GameItem item, out MarketQuoteRuntime.QuoteScope? scope)
    {
        var runtime = WorkroomDriver.Current?.MarketQuotes;
        scope = runtime?.Enter(item);
    }
    private static void Complete(MarketQuoteRuntime.QuoteScope? scope, bool includeEvents,
        bool playerSale, ref long value)
    {
        if (scope != null)
        {
            var result = scope.Owner.Complete(scope, value, includeEvents, playerSale);
            value = result;
        }
    }
    private static Exception? Finish(MarketQuoteRuntime.QuoteScope? scope, Exception? failure)
    {
        if (scope != null) scope.Owner.Finish(scope);
        return failure;
    }

    [HarmonyPatch(typeof(GameItem), nameof(GameItem.GetCurrentValue),
        new[] { typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(long) })]
    internal static class CurrentValuePatch
    {
        private static void Prefix(GameItem __instance, out MarketQuoteRuntime.QuoteScope? __state) => Enter(__instance, out __state);
        private static void Postfix(bool includeEvents, MarketQuoteRuntime.QuoteScope? __state, ref long __result)
            => Complete(__state, includeEvents, false, ref __result);
        private static Exception? Finalizer(MarketQuoteRuntime.QuoteScope? __state, Exception? __exception)
            => Finish(__state, __exception);
    }

    [HarmonyPatch(typeof(GameItem), nameof(GameItem.GetNegociatedValue), new Type[] { })]
    internal static class NegotiatedValuePatch
    {
        private static void Prefix(GameItem __instance, out MarketQuoteRuntime.QuoteScope? __state) => Enter(__instance, out __state);
        private static void Postfix(MarketQuoteRuntime.QuoteScope? __state, ref long __result)
            => Complete(__state, true, true, ref __result);
        private static Exception? Finalizer(MarketQuoteRuntime.QuoteScope? __state, Exception? __exception)
            => Finish(__state, __exception);
    }

    [HarmonyPatch(typeof(GameItem), nameof(GameItem.GetRefreshedValue), new Type[] { })]
    internal static class RefreshedValuePatch
    {
        private static void Prefix(GameItem __instance, out MarketQuoteRuntime.QuoteScope? __state) => Enter(__instance, out __state);
        private static void Postfix(MarketQuoteRuntime.QuoteScope? __state, ref long __result)
            => Complete(__state, true, false, ref __result);
        private static Exception? Finalizer(MarketQuoteRuntime.QuoteScope? __state, Exception? __exception)
            => Finish(__state, __exception);
    }

    [HarmonyPatch(typeof(GameItem), nameof(GameItem.GetValue),
        new[] { typeof(List<GameCharacterItem>), typeof(GameCharacterItem), typeof(bool) })]
    internal static class BaseValuePatch
    {
        private static void Prefix(GameItem __instance, out MarketQuoteRuntime.QuoteScope? __state) => Enter(__instance, out __state);
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(MarketQuoteRuntime.QuoteScope? __state, ref long __result)
            => Complete(__state, true, false, ref __result);
        private static Exception? Finalizer(MarketQuoteRuntime.QuoteScope? __state, Exception? __exception)
            => Finish(__state, __exception);
    }
}
