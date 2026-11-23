using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace PCExpansion;

internal static class ProductionSupplyHooks
{
    [HarmonyPatch(typeof(StoreClientListDict), nameof(StoreClientListDict.CreateStoreClient), new[] { typeof(string) })]
    internal static class Factory
    {
        private static bool Prefix(string identifier, ref StoreClient __result)
        {
            if (identifier != ProductionSupplyVisitors.MaterialsId && identifier != ProductionSupplyVisitors.DiesId) return true;
            __result = ProductionSupplyVisitors.Create(identifier == ProductionSupplyVisitors.MaterialsId
                ? ProductionSupplyChannel.Materials : ProductionSupplyChannel.Dies); return false;
        }
    }
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.OnShutterOpened), new Type[] { })]
    internal static class OpenDay
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(PlayerStore __instance) =>
            NpcSupplyHooks.RunOpeningTask("生产供货", () => WorkroomDriver.Current?.ProductionSupplies.OnShutterOpened(__instance));
    }
    [HarmonyPatch]
    internal static class World
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(StoreUIManager), nameof(StoreUIManager.OnNextClientArrived), Type.EmptyTypes);
            yield return AccessTools.DeclaredMethod(typeof(PlayerStore), "DismissCurrentClient", new[] { typeof(bool), typeof(bool), typeof(bool) });
            yield return AccessTools.DeclaredMethod(typeof(StoreClientMono), "OnArrived", Type.EmptyTypes);
        }
        private static void Postfix()
        {
            var owner = NativeGameAccess.ExistingStore;
            if (owner != null) WorkroomDriver.Current?.ProductionSupplies.WorldChanged(owner);
        }
    }
    [HarmonyPatch(typeof(StoreClientInstance), nameof(StoreClientInstance.IsClientBusinessDone), new[] { typeof(StoreClientInstance) })]
    internal static class BusinessDone
    {
        private static void Postfix(StoreClientInstance __0, ref bool __result)
        {
            if (__result && __0.GetClientBlueprint() is { } visitor && ProductionSupplyVisitors.IsSupplier(visitor) &&
                WorkroomDriver.Current?.ProductionSupplies.HasUnpostedStock(visitor) == true)
                __result = false;
        }
    }
    [HarmonyPatch(typeof(GameGridInventory), nameof(GameGridInventory.Expel), new[] { typeof(GameItem) })]
    internal static class CounterSpace
    {
        private static void Postfix(GameGridInventory __instance, bool __result)
        {
            if (__result) WorkroomDriver.Current?.ProductionSupplies.CounterChanged(__instance);
        }
    }
    [HarmonyPatch(typeof(GameItem), nameof(GameItem.GetSplitItem))]
    internal static class Split
    {
        private static void Prefix(GameItem __instance, int requestedAmount, out ProductionSupplyRuntime.SplitToken? __state) =>
            __state = WorkroomDriver.Current?.ProductionSupplies.BeginSplit(__instance, requestedAmount);
        private static void Postfix(GameItem __result, ProductionSupplyRuntime.SplitToken? __state)
        { if (__state != null) __state.Runtime.FinishSplit(__state, __result); }
    }
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.BuyItem))]
    internal static class Buy
    {
        [HarmonyPriority(Priority.Last)]
        private static void Prefix(PlayerStore __instance, bool __runOriginal, out ProductionSupplyRuntime.PurchaseCall? __state) =>
            __state = __runOriginal ? WorkroomDriver.Current?.ProductionSupplies.BeginPurchase(__instance) : null;
        private static void Postfix(bool __runOriginal, ProductionSupplyRuntime.PurchaseCall? __state)
        { if (__state != null) __state.Returned = __runOriginal; }
        private static Exception? Finalizer(Exception? __exception, ProductionSupplyRuntime.PurchaseCall? __state) => Finish(__state, __exception);
    }
    [HarmonyPatch(typeof(NegociationUIManager), nameof(NegociationUIManager.OnWholesaleClick))]
    internal static class Wholesale
    {
        [HarmonyPriority(Priority.Last)]
        private static void Prefix(bool __runOriginal, out ProductionSupplyRuntime.PurchaseCall? __state)
        {
            var owner = NativeGameAccess.ExistingStore;
            __state = __runOriginal && owner != null ? WorkroomDriver.Current?.ProductionSupplies.BeginPurchase(owner) : null;
        }
        private static void Postfix(bool __runOriginal, ProductionSupplyRuntime.PurchaseCall? __state)
        { if (__state != null) __state.Returned = __runOriginal; }
        private static Exception? Finalizer(Exception? __exception, ProductionSupplyRuntime.PurchaseCall? __state) => Finish(__state, __exception);
    }
    private static Exception? Finish(ProductionSupplyRuntime.PurchaseCall? call, Exception? failure)
    {
        if (call != null)
            try { call.Runtime.FinishPurchase(call); }
            catch (Exception error) { call.Runtime.PurchaseFailed(error); }
        return failure;
    }
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.OnItemBought))]
    internal static class Bought
    {
        private static void Postfix(PlayerStore __instance, GameItem gameItem, bool __runOriginal)
        { if (__runOriginal) WorkroomDriver.Current?.ProductionSupplies.ObservePurchase(__instance, gameItem); }
    }
}
