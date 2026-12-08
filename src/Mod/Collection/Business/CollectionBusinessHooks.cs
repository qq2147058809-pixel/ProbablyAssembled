using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using PCExpansion.FormalR02;

namespace PCExpansion;

// Harmony entry points resolve an owner once. Exit callbacks use the captured
// original scope instead of rediscovering a potentially newer driver.
internal static class CollectionBusinessHooks
{
    [HarmonyPatch]
    private static class GeneratedScavenging
    {
        private static MethodBase TargetMethod() => AccessTools.DeclaredMethod(typeof(ScavHelper),
            nameof(ScavHelper.GetRandomScavengedItem), new[] { typeof(GameItem).MakeByRefType() })
            ?? throw new MissingMethodException("ScavHelper.GetRandomScavengedItem(ref GameItem)");
        private static void Postfix(List<GameItem> __result)
        {
            var owner = WorkroomDriver.Current?.CollectionBusiness;
            if (owner == null || __result == null) return;
            try { owner.Generated(__result); }
            catch (Exception error) { owner.NativeFailure("generated-scavenging", __result, error); }
        }
    }
    [HarmonyPatch(typeof(GraphUtils), nameof(GraphUtils.TryAcceptAll), new[] { typeof(GraphNodeStorage), typeof(GameItem), typeof(int) })]
    private static class Accepted
    {
        private static void Prefix(GraphNodeStorage __0, GameItem __1, int __2, out CollectionBusinessRuntime.Acceptance? __state)
        {
            __state = null; var owner = WorkroomDriver.Current?.CollectionBusiness;
            if (owner == null) return;
            try { __state = owner.BeforeAccept(__0, __1, __2); }
            catch (Exception error) { owner.NativeFailure("accept-entry", __1, error); }
        }
        private static Exception? Finalizer(Exception? __exception, GameItem __1, int __result, CollectionBusinessRuntime.Acceptance? __state)
        {
            if (__state != null) __state.Runtime.AfterAccept(__state, __1, __result, __exception);
            return __exception;
        }
    }
    private sealed class OwnedState
    {
        internal readonly CollectionBusinessRuntime Owner;
        internal readonly CollectionBusinessContext Context;
        internal OwnedState(CollectionBusinessRuntime owner, CollectionBusinessContext context) { Owner = owner; Context = context; }
    }
    [HarmonyPatch(typeof(GeneralHelper), nameof(GeneralHelper.SetItemOwned), new[] { typeof(GameItem), typeof(bool) })]
    private static class Owned
    {
        private static void Prefix(GameItem __0, bool __1, out OwnedState? __state)
        {
            __state = null;
            var owner = WorkroomDriver.Current?.CollectionBusiness;
            if (owner == null || !__1 || __0 == null || ItemSetup.Restoring || GeneralHelper.IsItemOwned(__0)) return;
            var context = owner.NativeEntryContext();
            if (context != null) __state = new OwnedState(owner, context);
        }
        private static void Postfix(GameItem __0, OwnedState? __state)
        {
            if (__state == null) return;
            try { __state.Owner.Acquired(__0, __state.Context); }
            catch (Exception error) { __state.Owner.NativeFailure("native-owned", __0, error); }
        }
    }
    [HarmonyPatch(typeof(PlayerStore))]
    private static class Trade
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (var name in new[] { nameof(PlayerStore.BuyItem), nameof(PlayerStore.BuyItemFromTable), nameof(PlayerStore.SellItem) })
                yield return ModReflect.Target(typeof(PlayerStore), name,
                    name == nameof(PlayerStore.BuyItemFromTable) ? Type.EmptyTypes : new[] { typeof(GameItem) })
                    ?? throw new MissingMethodException("PlayerStore." + name);
        }
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(PlayerStore __instance, MethodBase __originalMethod, out CollectionBusinessRuntime.TradeScope? __state)
        {
            __state = null;
            if (!(NativeSaveHooks.Active?.Current(__instance) == true)) return true;
            var driver = WorkroomDriver.Current;
            if (driver?.CollectionBusiness is not { } owner) return true;
            // SessionReady can stop this driver while the native store remains live.
            if (driver.SessionAdmissionFailure != null && !driver.Enabled) return true;
            try {
                var stories = driver.NpcStories;
                if (stories != null && !stories.BeforeTrade(__instance,__instance.currentClientInstance?.GetClientBlueprint())) return false;
                return owner.BeginTrade(__instance, __originalMethod, out __state);
            }
            catch (Exception error) { owner.Report("trade-entry", error); return false; }
        }
        private static Exception? Finalizer(Exception? __exception, CollectionBusinessRuntime.TradeScope? __state)
        {
            if (__state != null) __state.Runtime.EndTrade(__state, __exception);
            return __exception;
        }
    }
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.OnItemBought), new[] { typeof(GameItem), typeof(int) })]
    private static class BoughtAmountPatch
    {
        private static void Prefix(PlayerStore __instance, GameItem gameItem, int cost)
        { WorkroomDriver.Current?.CollectionBusiness.BoughtCallback(__instance,gameItem,cost); }
    }
    [HarmonyPatch(typeof(StoreClient), nameof(StoreClient.OnItemBought), new[] { typeof(GameItem), typeof(int) })]
    private static class SoldAmountPatch
    {
        private static void Prefix(StoreClient __instance, GameItem __0, int __1)
        { WorkroomDriver.Current?.CollectionBusiness.SoldCallback(__instance,__0,__1); }
    }
    [HarmonyPatch(typeof(DialogUIManager), nameof(DialogUIManager.StartDialogue), new[] { typeof(Dialogue), typeof(bool) })]
    private static class Conversation
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix(ref Dialogue __0)
        {
            var owner = WorkroomDriver.Current?.CollectionBusiness;
            if (owner == null) return;
            try { owner.AttachDialogue(ref __0); }
            catch (Exception error) { owner.Report("dialogue-attach", error); }
        }
    }
}
