using System.Linq;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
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

    // Each native call supplies the actual this/foreach item, including equal-price
    // children in GetRefreshedValue. No quote-global identity inference is used.
    [HarmonyPatch]
    internal static class ConfigurationValuePatch
    {
        private static readonly Func<long, long, long, double, int, int, long> NativeCompose =
            (Func<long, long, long, double, int, int, long>)Delegate.CreateDelegate(
                typeof(Func<long, long, long, double, int, int, long>),
                AccessTools.Method(typeof(GameItem), "ComposeStagedValue"));
        private static readonly MethodInfo? ItemComposer = typeof(GameItem).GetMethod("ComposeItemValue",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null,
            new[] { typeof(long), typeof(long), typeof(long), typeof(long), typeof(double), typeof(int) }, null);

        private static IEnumerable<MethodBase> TargetMethods()
        {
            if (ItemComposer != null)
            {
                yield return ItemComposer;
                yield break;
            }
            // COMPAT_REV13_QUOTE: REV13 composes each price in the outer method.
            yield return AccessTools.Method(typeof(GameItem), nameof(GameItem.GetCurrentValue));
            yield return AccessTools.Method(typeof(GameItem), nameof(GameItem.GetNegociatedValue));
            yield return AccessTools.Method(typeof(GameItem), nameof(GameItem.GetRefreshedValue));
        }
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var source = instructions.ToList();
            var result = new List<CodeInstruction>();
            var code = source.Select(op => new CodeInstruction(op)).ToList();
            // ComposeItemValue already has the current item, even for refreshed container children.
            // Its nonempty-liquid event path never calls ComposeStagedValue and stays native.
            CodeInstruction? itemLoad = ItemComposer == null ? null : new CodeInstruction(OpCodes.Ldarg_0);
            var replaced = 0;
            for (var index = 0; index < code.Count; index++)
            {
                var instruction = code[index];
                // COMPAT_REV13_QUOTE: recover the receiver of the outer method's complex-value call.
                if (ItemComposer == null && instruction.Calls(AccessTools.Method(typeof(GameItem), nameof(GameItem.GetComplexeItemValue))))
                    itemLoad = index > 0 ? code[index - 1] : null;
                if (instruction.Calls(AccessTools.Method(typeof(GameItem), "ComposeStagedValue")))
                {
                    if (itemLoad == null) return PatchCompatibility.Keep(source, "market configuration quote");
                    var load = new CodeInstruction(itemLoad.opcode, itemLoad.operand);
                    load.labels.AddRange(instruction.labels); instruction.labels.Clear();
                    result.Add(load);
                    instruction = new CodeInstruction(System.Reflection.Emit.OpCodes.Call,
                        AccessTools.Method(typeof(ConfigurationValuePatch), nameof(ComposeForItem)));
                    replaced++;
                }
                result.Add(instruction);
            }
            if (replaced != 1) return PatchCompatibility.Keep(source, "market configuration quote");
            return result;
        }
        private static long ComposeForItem(long totalBaseValue, long innateMult, long marketMult,
            double finalFactor, int miscValue, int marketScaledValue, GameItem item)
        {
            var runtime = WorkroomDriver.Current?.MarketQuotes;
            if (runtime != null && runtime.TryCompose(item, totalBaseValue, innateMult, marketMult,
                finalFactor, miscValue, marketScaledValue, out var result)) return result;
            return NativeCompose(totalBaseValue, innateMult, marketMult, finalFactor, miscValue, marketScaledValue);
        }
    }

    [HarmonyPatch(typeof(GameItem), "ValueModifier")]
    internal static class BarterConfigurationPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var source = instructions.ToList();
            var result = new List<CodeInstruction>();
            var replaced = 0;
            foreach (var instruction in source.Select(op => new CodeInstruction(op)))
            {
                if (instruction.Calls(AccessTools.PropertyGetter(typeof(GameItem), "unitValue")))
                {
                    var vendorLoad = new CodeInstruction(System.Reflection.Emit.OpCodes.Ldarg_2);
                    vendorLoad.labels.AddRange(instruction.labels); instruction.labels.Clear();
                    result.Add(vendorLoad);
                    instruction.opcode = System.Reflection.Emit.OpCodes.Call;
                    instruction.operand = AccessTools.Method(typeof(BarterConfigurationPatch), nameof(ConfigurationBase));
                    replaced++;
                }
                result.Add(instruction);
            }
            if (replaced != 1) return PatchCompatibility.Keep(source, "market barter quote");
            return result;
        }
        private static long ConfigurationBase(GameItem item, GameCharacterItem vendor)
        {
            var runtime = WorkroomDriver.Current?.MarketQuotes;
            if (runtime == null || vendor == null || !GeneralHelper.IsItemOwned(item)) return item.unitValue;
            var profile = item.FindItemFeatureByID(CaseEconomy.MachinePriceFeatureId);
            var factor = profile != null && !profile.isDisabled ? 1 + profile.GetCurrentValueMod() / 100.0 : 1;
            return runtime.TryCompose(item, item.unitValue, 0, 0, factor, 0, 0, out var result) ? result : item.unitValue;
        }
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
        private static void Postfix(GameItem __instance, MarketQuoteRuntime.QuoteScope? __state, ref long __result)
        {
            Complete(__state, true, true, ref __result);
            // BuyItem and wholesale both charge one negotiated quote per physical stack.
            if (__instance.unitCount > 1 && __instance.IsTag(ProductionSupplyRuntime.StockTag) &&
                ProductionCatalog.IsDieSupply(__instance.identifier) && !GeneralHelper.IsItemOwned(__instance))
                __result *= __instance.unitCount;
        }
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
