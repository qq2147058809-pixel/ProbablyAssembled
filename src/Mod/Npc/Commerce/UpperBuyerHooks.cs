using System;
using HarmonyLib;

namespace PCExpansion;

/// <summary>Native upper-buyer callbacks; stock uses the commerce owner captured by the original call.</summary>
internal static class UpperBuyerHooks
{
    [HarmonyPatch(typeof(TypeHelper), nameof(TypeHelper.GetTypeDisplayName), new[] { typeof(System.String) })]
    internal static class ShowcaseNamePatch
    {
        private static bool Prefix(string __0, ref string __result)
        {
            if (Core.Clean(__0) != UpperBuyerClients.ShowcaseType) return true;
            __result = LanguageText.Get("showcase.pc_buyer.reason");
            return false;
        }
    }

    [HarmonyPatch(typeof(TypeHelper), nameof(TypeHelper.GetTypeColor), new[] { typeof(System.String) })]
    internal static class ShowcaseColorPatch
    {
        private static bool Prefix(string __0, ref UnityEngine.Color __result)
        {
            if (Core.Clean(__0) != UpperBuyerClients.ShowcaseType) return true;
            __result = new UnityEngine.Color(0.34f, 0.65f, 0.34f, 1f);
            return false;
        }
    }

    [HarmonyPatch(typeof(SpriteDict), nameof(SpriteDict.GetSprite), new[] { typeof(System.String) })]
    internal static class PortraitSpritePatch
    {
        private static bool Prefix(string key, ref UnityEngine.Sprite __result)
        {
            if (Core.Clean(key) != UpperBuyerClients.SpriteKey) return true;
            try
            {
                var sprite = ItemSprites.Get(UpperBuyerClients.SpriteKey);
                if (sprite == null) return true;
                __result = sprite;
                return false;
            }
            catch (Exception ex)
            {
                Core.Log?.Warning("加载上城区电脑收购商立绘失败：" + ex.Message);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(ShowcaseHelper), nameof(ShowcaseHelper.GetDisplayCaseType), new Type[] { })]
    internal static class ShowcaseFactoryRegistrationPatch
    {
        private static void Prefix()
        {
            try { UpperBuyerClients.EnsureRegistered(); }
            catch (Exception ex) { Core.Log?.Error("注册上城区电脑收购商失败：" + ex); }
        }

        private static void Postfix(ref System.Collections.Generic.List<string> __result)
        {
            try
            {
                if (__result == null || !UpperBuyerTrading.HasEligibleShowcaseItem()) return;
                for (var i = 0; i < __result.Count; i++)
                    if (Core.Clean(__result[i]) == UpperBuyerClients.ShowcaseType) return;
                __result.Add(UpperBuyerClients.ShowcaseType);
                Core.Debug("展示窗含完好 T4/T5 配件或含高阶配件的合格整机，加入电脑收购商候选。");
            }
            catch (Exception ex) { Core.Log?.Warning("加入上城区电脑收购商展示窗候选失败：" + ex); }
        }
    }

    [HarmonyPatch(typeof(ShowcaseHelper), nameof(ShowcaseHelper.CreateClientByStockType), new[] { typeof(System.String) })]
    internal static class ShowcaseClientFactoryPatch
    {
        private static bool Prefix(string type, ref string __result)
        {
            if (Core.Clean(type) != UpperBuyerClients.ShowcaseType) return true;
            __result = UpperBuyerClients.Id;
            return false;
        }
    }

    [HarmonyPatch(typeof(StoreClientListDict), nameof(StoreClientListDict.CreateStoreClient), new[] { typeof(System.String) })]
    internal static class ClientRestorePatch
    {
        private static bool Prefix(string identifier, ref StoreClient __result)
        {
            if (Core.Clean(identifier) != UpperBuyerClients.Id) return true;
            try
            {
                __result = UpperBuyerClients.Create();
                return false;
            }
            catch (Exception ex)
            {
                Core.Log?.Error("恢复上城区电脑收购商失败：" + ex);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(StoreClient), nameof(StoreClient.IsClientBuyingThisItem), new[] { typeof(GameItem) })]
    internal static class PurchaseFilterPatch
    {
        private static void Postfix(StoreClient __instance, GameItem gameItem, ref bool __result)
        {
            if (!UpperBuyerClients.IsBuyer(__instance)) return;
            try
            {
                __result = UpperBuyerTrading.IsAllowedPurchase(gameItem);
                // 原生摆货在 IsClientBuyingThisItem=false 时直接读取拒收对白。
                if (!__result && UpperBuyerTrading.HasLowTierPurchasePart(gameItem))
                    __instance.placedWrongItemWhenSellingToDialogue = new Dialogue().SetText(
                        __instance.displayName, LanguageText.Get("npc.refusal.upper.low_tier"));
                else if (!__result)
                    __instance.placedWrongItemWhenSellingToDialogue = UpperBuyerTrading.RefusalDialogue(__instance, gameItem);
            }
            catch (Exception ex) { Core.Log?.Warning("上城区电脑拒收对白生成失败：" + ex.Message); }
        }
    }

    [HarmonyPatch(typeof(StoreClient), nameof(StoreClient.IsClientRefusingItem))]
    internal static class RefusalFilterPatch
    {
        private static void Postfix(StoreClient __instance, GameItem gameItem, ref bool __result)
        {
            if (!UpperBuyerClients.IsBuyer(__instance)) return;
            __result = !UpperBuyerTrading.IsAllowedPurchase(gameItem);
            if (__result) __instance.placedWrongItemWhenSellingToDialogue = UpperBuyerTrading.RefusalDialogue(__instance, gameItem);
        }
    }

    [HarmonyPatch(typeof(StoreClient), nameof(StoreClient.HasBudgetLeftToBuy), new[] { typeof(GameItem) })]
    internal static class BudgetFilterPatch
    {
        private static void Postfix(StoreClient __instance, GameItem gameItem, ref bool __result)
        {
            if (UpperBuyerClients.IsBuyer(__instance) && !UpperBuyerTrading.IsAllowedPurchase(gameItem)) __result = false;
        }
    }

    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.PlacedItemForSelling), new[] { typeof(GameItem) })]
    internal static class SaleEligibilityPatch
    {
        private static bool Prefix(PlayerStore __instance, GameItem targetItem, out bool __state)
        {
            __state = false;
            if (!UpperBuyerClients.IsBuyer(__instance.currentClientInstance?.GetClientBlueprint()) || targetItem == null) return true;
            if (!CaseEconomy.TryEvaluateForSale(targetItem)) return false;
            UpperBuyerTrading.RefreshPurchaseEligibility(targetItem);
            try { __state = !UpperBuyerTrading.IsAllowedPurchase(targetItem) && UpperBuyerTrading.HasLowTierPurchasePart(targetItem); }
            catch (Exception ex) { Core.Log?.Warning("上城区拒收原因读取失败：" + ex.Message); }
            return true;
        }

        private static void Postfix(PlayerStore __instance, GameItem targetItem, bool __state)
        {
            if (!__state) return;
            try
            {
                var client = __instance.currentClientInstance?.GetClientBlueprint();
                if (!UpperBuyerClients.IsBuyer(client) || client!.clientIntent != StoreClient.ClientIntent.SELLNBUY) return;
                var dialogue = new Dialogue().SetText(client.displayName,
                    LanguageText.Get("npc.refusal.upper.low_tier"));
                var shown = DialogUIManager.Instance?.StartDialogue(dialogue, true) == true;
                Core.Debug("[电脑拒收对白] " + Core.Clean(targetItem.identifier) +
                    "，npc.refusal.upper.low_tier，已显示=" + shown);
            }
            catch (Exception ex) { Core.Log?.Warning("上城区拒收对白显示失败：" + ex.Message); }
        }
    }

    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.CanSellThisItem), new[] { typeof(GameItem), typeof(System.Boolean) })]
    internal static class CanSellFilterPatch
    {
        private static bool Prefix(PlayerStore __instance, GameItem gameItem, ref bool __result, out bool __state)
        {
            __state = true;
            if (!UpperBuyerClients.IsBuyer(__instance.currentClientInstance?.GetClientBlueprint()) || gameItem == null) return true;
            if (!CaseEconomy.TryEvaluateForSale(gameItem))
            {
                __state = false;
                __result = false;
                return false;
            }
            UpperBuyerTrading.RefreshPurchaseEligibility(gameItem);
            return true;
        }

        private static void Postfix(PlayerStore __instance, GameItem gameItem, ref bool __result, bool __state)
        {
            if (!__state) { __result = false; return; }
            if (UpperBuyerClients.IsBuyer(__instance.currentClientInstance?.GetClientBlueprint()))
                __result = UpperBuyerTrading.IsAllowedPurchase(gameItem) && __result;
        }
    }

    [HarmonyPatch(typeof(GameItem), nameof(GameItem.GetNegociatedValue), new Type[] { })]
    internal static class TransactionPricePatch
    {
        private static void Prefix(GameItem __instance)
        {
            try
            {
                var client = PlayerStore.Instance?.currentClientInstance?.GetClientBlueprint();
                if (!UpperBuyerClients.IsBuyer(client)) return;

                if (GeneralHelper.IsItemOwned(__instance))
                {
                    // 原版 UL_TIPS 已解锁时同样使用 tips ID；只添加一次，避免双重小费。
                    // 在估价前添加，柜台报价、预算检查和最终成交价保持一致。
                    if (UpperBuyerTrading.IsAllowedPurchase(__instance) && !__instance.IsAlreadyContainFeatureWithId("tips"))
                        __instance.AddItemFeature(ItemFeatureList.Pourboire());
                }
                else if (__instance.IsTag(UpperBuyerClients.StockTag) && !__instance.IsAlreadyContainFeatureWithId("discount"))
                {
                    __instance.AddItemFeature(ItemFeatureList.Discount(-10));
                }
                else if (__instance.IsTag(UpperBuyerClients.StockTag))
                {
                    // Existing stock can retain the old 30% feature across saves.
                    __instance.FindItemFeatureByID("discount")?.SetValueModifier(-10);
                }
            }
            catch (Exception ex) { Core.Log?.Warning("同步上城区交易词条失败：" + ex.Message); }
        }
    }

    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.BuyItem), new[] { typeof(GameItem) })]
    internal static class RemoveStockMarkerPatch
    {
        private static void Postfix(PlayerStore __instance, GameItem item)
        {
            if (item != null && UpperBuyerClients.IsBuyer(__instance.currentClientInstance?.GetClientBlueprint()) && item.IsTag(UpperBuyerClients.StockTag))
                item.DisableTag(UpperBuyerClients.StockTag, false);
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
                if (store != null && UpperBuyerClients.IsBuyer(client)) __state.StockUpperBuyer(store, client!);
            }
            catch (Exception ex) { Core.Log?.Error("上城区电脑收购商上柜失败：" + ex); }
        }
    }
}
