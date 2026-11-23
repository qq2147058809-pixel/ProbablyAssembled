using System;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using HarmonyLib;

namespace PCExpansion;

internal static class ProcurementHooks
{
    [HarmonyPatch(typeof(MiscItemDirectory), nameof(MiscItemDirectory.Handnote))]
    internal static class HandnotePresentation
    {
        private static void Postfix(GameItem __result) => __result.onLoaded += ProcurementVisitors.ApplyNoteText;
    }
    [HarmonyPatch(typeof(StoreClientListDict), nameof(StoreClientListDict.CreateStoreClient), new[] { typeof(string) })]
    internal static class Factory
    {
        private static bool Prefix(string identifier, ref StoreClient __result)
        {
            if (identifier != ProcurementVisitors.FactoryId && identifier != ProcurementVisitors.EnterpriseId) return true;
            __result = ProcurementVisitors.Create(identifier == ProcurementVisitors.FactoryId ? ProductionContractChannel.Factory : ProductionContractChannel.Enterprise); return false;
        }
    }
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.OnShutterOpened), new Type[] { })]
    internal static class Open
    { [HarmonyPriority(Priority.Last)] private static void Postfix(PlayerStore __instance) =>
            NpcSupplyHooks.RunOpeningTask("采购来客", () => WorkroomDriver.Current?.Procurement.OnShutterOpened(__instance)); }
    [HarmonyPatch]
    internal static class World
    {
        private static IEnumerable<MethodBase> TargetMethods()
        { yield return AccessTools.DeclaredMethod(typeof(StoreUIManager), nameof(StoreUIManager.OnNextClientArrived), Type.EmptyTypes);
            yield return AccessTools.DeclaredMethod(typeof(PlayerStore), "DismissCurrentClient", new[] { typeof(bool), typeof(bool), typeof(bool) });
            yield return AccessTools.DeclaredMethod(typeof(StoreClientMono), "OnArrived", Type.EmptyTypes); }
        private static void Postfix()
        { var owner = NativeGameAccess.ExistingStore; if (owner != null) WorkroomDriver.Current?.Procurement.WorldChanged(owner); }
    }
    [HarmonyPatch(typeof(StoreClient), nameof(StoreClient.IsClientRefusingItem))]
    internal static class Refusal
    {
        private static void Prefix(StoreClient __instance, ref bool ignoreContents)
        { if (ProcurementVisitors.IsBuyer(__instance)) ignoreContents = true; }
        private static void Postfix(StoreClient __instance, GameItem gameItem, ref bool __result)
        { if (!__result && ProcurementVisitors.IsBuyer(__instance)) __result = WorkroomDriver.Current?.Procurement.Allows(__instance, gameItem) != true; }
    }
    [HarmonyPatch(typeof(NegociationUIManager), "BuildSignature", new[] { typeof(StoreClient) })]
    internal static class DisplayQuery
    {
        private static void Prefix(StoreClient __0, out IDisposable? __state) =>
            __state = ProcurementVisitors.IsBuyer(__0) ? ProductionContractMatchAdapter.BeginDisplayQuery() : null;
        private static Exception? Finalizer(Exception? __exception, IDisposable? __state)
        { __state?.Dispose(); return __exception; }
    }
    [HarmonyPatch(typeof(GameItem), nameof(GameItem.GetNegociatedValue))]
    internal static class Price
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(GameItem __instance, ref long __result)
        { if (WorkroomDriver.Current?.Procurement.TryQuote(__instance, __result, out var price) == true) __result = price; }
    }
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.BuyAllItemFromTable))]
    internal static class NoteTablePurchase
    {
        private static bool Prefix(PlayerStore __instance) =>
            WorkroomDriver.Current?.Procurement.BuyNotesFromTable(__instance) != true;
    }
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.BuyItem))]
    internal static class NoteBought
    {
        private static void Prefix(PlayerStore __instance, GameItem item, out Action? __state) =>
            __state = WorkroomDriver.Current?.Procurement.NotePurchase(__instance, item);
        private static void Postfix(bool __runOriginal, Action? __state)
        { if (__runOriginal) __state?.Invoke(); }
    }
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.SellItem))]
    internal static class Sell
    {
        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(PlayerStore __instance, GameItem item, bool __runOriginal, out ProcurementRuntime.SaleCall? __state)
        {
            __state = null;
            if (!__runOriginal) return true;
            return WorkroomDriver.Current?.Procurement.BeginSale(__instance, item, out __state) ?? true;
        }
        private static void Postfix(bool __runOriginal, ProcurementRuntime.SaleCall? __state)
        { if (__state != null) __state.Returned = __runOriginal; }
        private static Exception? Finalizer(Exception? __exception, ProcurementRuntime.SaleCall? __state)
        { if (__state != null) __state.Runtime.EndSale(__state, __exception); return __exception; }
    }
    [HarmonyPatch(typeof(StoreClient), nameof(StoreClient.OnItemBought))]
    internal static class Bought
    { private static void Prefix(StoreClient __instance, GameItem item, int cost) => WorkroomDriver.Current?.Procurement.ObserveBought(__instance, item, cost); }
    [HarmonyPatch(typeof(NegociationUIManager), nameof(NegociationUIManager.SellMultiple))]
    internal static class Batch
    { private static bool Prefix(List<GameItem> items) => WorkroomDriver.Current?.Procurement.ValidateBatch(items) ?? true; }
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.SellAllItemFromTable))]
    internal static class LegacyBatch
    {
        private static bool Prefix(PlayerStore __instance)
        {
            if (!ProcurementVisitors.IsBuyer(__instance.currentClientInstance?.GetClientBlueprint())) return true;
            if (EmporiumEntry.Instance != null && NegociationUIManager.Instance != null)
                NegociationUIManager.Instance.SellMultiple(EmporiumEntry.Instance.backInvinvElement.childItems.Where(GeneralHelper.IsItemOwned).ToList());
            return false;
        }
    }
    [HarmonyPatch(typeof(StoreClientInstance), nameof(StoreClientInstance.IsClientBusinessDone))]
    internal static class Done
    {
        private static bool Prefix(StoreClientInstance currentInstance, ref bool __result)
        { var client = currentInstance?.GetClientBlueprint(); if (!ProcurementVisitors.IsBuyer(client)) return true;
            __result = WorkroomDriver.Current?.Procurement.BusinessDone(client!) == true; return false; }
    }
}
