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
            __result = NpcSupplier.Create(id);
            return false;
        }
    }

    [HarmonyPatch(typeof(StoreUIManager), nameof(StoreUIManager.OnNextClientArrived), new Type[] { })]
    internal static class ArrivalStockPatch
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix()
        {
            {
                var store = NativeGameAccess.ExistingStore;
                var client = store?.currentClientInstance?.GetClientBlueprint();
                if (NpcSupplier.IsSupplier(client)) WorkroomDriver.Current?.NpcCommerce.StockSupplier(client!);
            }
        }
    }

    [HarmonyPatch(typeof(StoreClient), nameof(StoreClient.OnIntroduced), new Type[] { })]
    internal static class IntroductionStockPatch
    {
        private static void Prefix(StoreClient __instance)
        {
            if (!NpcSupplier.IsSupplier(__instance)) return;
            { WorkroomDriver.Current?.NpcCommerce.StockSupplier(__instance); }
        }
    }


    internal static void RunOpeningTask(string task, Action action)
    {
        try { action(); }
        catch (Exception error) { Core.Log?.Warning("开店任务未完成（" + task + "）：" + error); }
    }

    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.OnShutterOpened), new Type[] { })]
    internal static class DailySupplierPatch
    {
        private static void Prefix(PlayerStore __instance) => RunOpeningTask("阵营开店记录", () => FactionCommerce.RecordOpening(__instance));

        [HarmonyPriority(Priority.Last)]
        private static void Postfix(PlayerStore __instance)
        {
            RunOpeningTask("供货来客", () => WorkroomDriver.Current?.NpcCommerce.OnShutterOpened(__instance));
            // Finish independent schedules even when one supplier fails.
            RunOpeningTask("江白剧情", () => WorkroomDriver.Current?.JiangbaiStory.Update(__instance));
            RunOpeningTask("周四来客", () => WorkroomDriver.Current?.NpcCommerce.QueueThursday(__instance));
            RunOpeningTask("预订送货", () => WorkroomDriver.Current?.ServerOrders.OnShutterOpened(__instance));
            RunOpeningTask("洛夕剧情", () => WorkroomDriver.Current?.LuoxiStory.OnShutterOpened(__instance));
            RunOpeningTask("挖矿教学", () => WorkroomDriver.Current?.LuoxiMining.OnOpenDay(__instance));
            RunOpeningTask("江白来访", () => WorkroomDriver.Current?.JiangbaiStory.OnShutterOpened(__instance));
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
