using System;
using HarmonyLib;
namespace PCExpansion;

internal static class NpcSupplyHooks
{
    [HarmonyPatch(typeof(StoreClientListDict), nameof(StoreClientListDict.CreateStoreClient), new[] { typeof(System.String) })]
    internal static class ClientFactoryPatch
    {
        private static bool Prefix(string identifier, ref StoreClient __result)
        {
            var id = Core.Clean(identifier);
            if (id == CollectionShops.MerchantId)
            { __result = CollectionShops.CreateMerchant(); return false; }
            if (!NpcSupplier.IsSupplierId(id)) return true;
            try
            {
                __result = NpcSupplier.Create(id);
                return false;
            }
            catch (Exception ex)
            {
                Core.Log?.Error("创建或恢复电脑供应者失败：" + ex);
                __result = null!;
                return false;
            }
        }
    }

    [HarmonyPatch(typeof(StoreUIManager), nameof(StoreUIManager.OnNextClientArrived), new Type[] { })]
    internal static class ArrivalStockPatch
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix()
        {
            try
            {
                var store = NativeGameAccess.ExistingStore;
                var client = store?.currentClientInstance?.GetClientBlueprint();
                if (NpcSupplier.IsSupplier(client)) WorkroomDriver.Current?.NpcCommerce.StockSupplier(client!);
            }
            catch (Exception error) { Core.Log?.Error("电脑材料卖家上柜失败：" + error); }
        }
    }

    [HarmonyPatch(typeof(StoreClient), nameof(StoreClient.OnIntroduced), new Type[] { })]
    internal static class IntroductionStockPatch
    {
        private static void Prefix(StoreClient __instance)
        {
            if (!NpcSupplier.IsSupplier(__instance)) return;
            try { WorkroomDriver.Current?.NpcCommerce.StockSupplier(__instance); }
            catch (Exception ex) { Core.Log?.Error("电脑材料卖家交易前补全库存失败：" + ex); }
        }
    }


    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.OnShutterOpened), new Type[] { })]
    internal static class DailySupplierPatch
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(PlayerStore __instance)
        {
            try { WorkroomDriver.Current?.NpcCommerce.OnShutterOpened(__instance); }
            catch (Exception error) { Core.Log?.Error("电脑供应者每日安排失败：" + error); }
            // 原版和随机供应者的当日安排都结束后，再把周四江白固定到队首。
            WorkroomDriver.Current?.JiangbaiStory.Update(__instance);
            WorkroomDriver.Current?.NpcCommerce.QueueThursday(__instance);
            // 剧情访客优先于预订送货；0504 普通电话访客仍独立留在队列中。
            WorkroomDriver.Current?.ServerOrders.OnShutterOpened(__instance);
            WorkroomDriver.Current?.LuoxiStory.OnShutterOpened(__instance);
            WorkroomDriver.Current?.JiangbaiStory.OnShutterOpened(__instance);
        }
    }
    [HarmonyPatch(typeof(GameItemElement), nameof(GameItemElement.Destroy), new Type[] { })]
    internal static class CandidateDestroyPatch
    {
        private static void Prefix(GameItemElement __instance, out NpcCommerceRuntime? __state)
        {
            __state = WorkroomDriver.Current?.NpcCommerce;
            __state?.ObserveDestroy(__instance, true);
        }
        private static Exception? Finalizer(GameItemElement __instance, NpcCommerceRuntime? __state, Exception? __exception)
        { __state?.ObserveDestroy(__instance, false, __exception); return __exception; }
    }
}
