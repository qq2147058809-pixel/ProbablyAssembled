using System;
using HarmonyLib;

namespace PCExpansion;

/// <summary>Native security-merchant callbacks and interruption of the shared introduction receipt.</summary>
internal static class SecurityMerchantHooks
{
    [HarmonyPatch(typeof(StoreClientListDict), nameof(StoreClientListDict.CreateStoreClient), new[] { typeof(System.String) })]
    internal static class RestoreFactoryPatch
    {
        private static bool Prefix(string identifier, ref StoreClient __result)
        {
            if (Core.Clean(identifier) != SecurityMerchantClients.Id) return true;
            try { __result = SecurityMerchantClients.Create(); }
            catch (Exception ex) { Core.Log?.Error("恢复江白失败：" + ex); __result = null!; }
            return false;
        }
    }

    [HarmonyPatch(typeof(SpriteDict), nameof(SpriteDict.GetSprite), new[] { typeof(System.String) })]
    internal static class PortraitPatch
    {
        private static bool Prefix(string key, ref UnityEngine.Sprite __result)
        {
            if (Core.Clean(key) != SecurityMerchantClients.SpriteKey) return true;
            var portrait = ItemSprites.Get(SecurityMerchantClients.SpriteKey);
            if (portrait == null) return true;
            __result = portrait;
            return false;
        }
    }

    [HarmonyPatch(typeof(StoreReputation), nameof(StoreReputation.OnItemTraded), new[] { typeof(System.String), typeof(System.Int32), typeof(System.Int32), typeof(StoreClient), typeof(System.Boolean), typeof(GameItem) })]
    internal static class ReputationPatch
    {
        private static void Prefix(ref string factionId, StoreClient storeClient, bool isPlayerSold,
            GameItem gameItem)
        {
            if (SecurityMerchantClients.IsMerchant(storeClient) && !isPlayerSold && SeizureBoxes.IsBox(gameItem))
                factionId = StoreClient.FACTION_SECURITY;
        }
    }

    [HarmonyPatch(typeof(StoreUIManager), nameof(StoreUIManager.OnNextClientArrived), new Type[] { })]
    internal static class ArrivalStockPatch
    {
        private static void Prefix(out NpcCommerceRuntime? __state) => __state = WorkroomDriver.Current?.NpcCommerce;

        [HarmonyPriority(Priority.Last)]
        private static void Postfix(bool __runOriginal, NpcCommerceRuntime? __state)
        {
            if (!__runOriginal || __state == null) return;
            try
            {
                var store = PlayerStore.Instance;
                var client = store?.currentClientInstance?.GetClientBlueprint();
                if (store != null && SecurityMerchantClients.IsMerchant(client)) __state.StockSecurity(store, client!);
                BusinessRuntime.Wake();
            }
            catch (Exception ex) { Core.Log?.Error("江白上柜失败：" + ex); }
        }
    }

    [HarmonyPatch(typeof(StoreClient), nameof(StoreClient.OnIntroduced), new Type[] { })]
    internal static class IntroductionStockPatch
    {
        private static void Prefix(StoreClient __instance)
        {
            if (!SecurityMerchantClients.IsMerchant(__instance)) return;
            var store = PlayerStore.Instance;
            if (store != null) WorkroomDriver.Current?.NpcCommerce.StockSecurity(store, __instance);
        }
    }

    [HarmonyPatch(typeof(DialogUIManager), "InterruptDialog", new Type[] { })]
    internal static class IntroductionInterruptPatch
    {
        private static void Prefix() => WorkroomDriver.Current?.NpcCommerce.InvalidateIntroductions();
    }
}
