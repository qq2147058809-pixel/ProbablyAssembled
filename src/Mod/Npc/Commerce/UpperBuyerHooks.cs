using System;
using HarmonyLib;
using System.Linq;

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
            { UpperBuyerClients.EnsureRegistered(); }
        }

        private static void Postfix(ref System.Collections.Generic.List<string> __result)
        {
            {
                if (__result == null || !UpperBuyerTrading.HasEligibleShowcaseItem()) return;
                for (var i = 0; i < __result.Count; i++)
                    if (Core.Clean(__result[i]) == UpperBuyerClients.ShowcaseType) return;
                __result.Add(UpperBuyerClients.ShowcaseType);
                Core.Debug("展示窗含完好 T4/T5 配件或含高阶配件的合格整机，加入电脑收购商候选。");
            }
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
            __result = UpperBuyerClients.Create();
            return false;
        }
    }

    [HarmonyPatch(typeof(StoreClient), nameof(StoreClient.IsClientBuyingThisItem), new[] { typeof(GameItem) })]
    internal static class PurchaseFilterPatch
    {
        private static void Postfix(StoreClient __instance, GameItem gameItem, ref bool __result)
        {
            if (!UpperBuyerClients.IsBuyer(__instance)) return;
            {
                __result = CanSellFilterPatch.Allowed(__instance, gameItem);
                // 原生摆货在 IsClientBuyingThisItem=false 时直接读取拒收对白。
                if (!__result && CanSellFilterPatch.HasLowTier(__instance, gameItem))
                    __instance.placedWrongItemWhenSellingToDialogue = new Dialogue().SetText(
                        __instance.displayName, LanguageText.Get("npc.refusal.upper.low_tier"));
                else if (!__result)
                    __instance.placedWrongItemWhenSellingToDialogue = UpperBuyerTrading.RefusalDialogue(__instance, gameItem);
            }
        }
    }

    [HarmonyPatch(typeof(StoreClient), nameof(StoreClient.IsClientRefusingItem))]
    internal static class RefusalFilterPatch
    {
        private static void Postfix(StoreClient __instance, GameItem gameItem, ref bool __result)
        {
            if (!UpperBuyerClients.IsBuyer(__instance)) return;
            __result = !CanSellFilterPatch.Allowed(__instance, gameItem);
            if (__result) __instance.placedWrongItemWhenSellingToDialogue = UpperBuyerTrading.RefusalDialogue(__instance, gameItem);
        }
    }

    [HarmonyPatch(typeof(StoreClient), nameof(StoreClient.HasBudgetLeftToBuy), new[] { typeof(GameItem) })]
    internal static class BudgetFilterPatch
    {
        private static void Postfix(StoreClient __instance, GameItem gameItem, ref bool __result)
        {
            if (__result && UpperBuyerClients.IsBuyer(__instance)) __result = CanSellFilterPatch.Allowed(__instance, gameItem);
        }
    }

    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.PlacedItemForSelling), new[] { typeof(GameItem) })]
    internal static class SaleEligibilityPatch
    {
        private static bool Prefix(PlayerStore __instance, GameItem targetItem, out bool __state)
        {
            __state = false;
            if (!UpperBuyerClients.IsBuyer(__instance.currentClientInstance?.GetClientBlueprint()) || targetItem == null) return true;
            if (!CaseEconomy.TryReadSaleCase(targetItem, out var evaluated)) return false;
            var allowed = UpperBuyerTrading.RefreshPurchaseEligibility(targetItem, evaluated);
            __state = !allowed && (evaluated.HasValue && !targetItem.IsTag(ComponentCatalog.BrokenTag)
                ? evaluated.Value.Parts.Any(part => part.Tier is 1 or 2)
                : UpperBuyerTrading.HasLowTierPurchasePart(targetItem));
            return true;
        }

        private static void Postfix(PlayerStore __instance, GameItem targetItem, bool __state)
        {
            if (!__state) return;
            {
                var client = __instance.currentClientInstance?.GetClientBlueprint();
                if (!UpperBuyerClients.IsBuyer(client) || client!.clientIntent != StoreClient.ClientIntent.SELLNBUY) return;
                var dialogue = new Dialogue().SetText(client.displayName,
                    LanguageText.Get("npc.refusal.upper.low_tier"));
                var shown = DialogUIManager.Instance?.StartDialogue(dialogue, true) == true;
                Core.Debug("[电脑拒收对白] " + Core.Clean(targetItem.identifier) +
                    "，npc.refusal.upper.low_tier，已显示=" + shown);
            }
        }
    }

    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.CanSellThisItem), new[] { typeof(GameItem), typeof(System.Boolean) })]
    internal static class CanSellFilterPatch
    {
        // Nested native buyer filters run synchronously. Only this invocation owns the
        // evaluated case; a nested CanSellThisItem gets its own scope and finalizer.
        [ThreadStatic] private static CaseCheck? current;
        private sealed class CaseCheck
        {
            internal readonly CaseCheck? Parent = current;
            internal readonly PlayerStore Store;
            internal readonly StoreClient Buyer;
            internal readonly GameItem Item;
            internal readonly bool Allowed, LowTier;
            private readonly StoreClientInstance visit;
            private readonly string run, identifier;
            private readonly int slot, uid;
            private readonly WorkroomStorageState? storage = WorkroomDriver.Current?.Storage.State;
            private readonly long? epoch;
            private readonly string? machine, crate;
            private readonly bool broken, component;
            private readonly object models = ComponentCatalog.Models;

            internal CaseCheck(PlayerStore store, StoreClient buyer, GameItem item, bool allowed, CaseEconomy.EvaluatedCase facts)
            {
                Store = store; Buyer = buyer; Item = item; visit = store.currentClientInstance;
                run = store.runID; slot = store.saveSlotId; uid = item.uniqueId; identifier = item.identifier;
                epoch = storage?.Epoch; Allowed = allowed; LowTier = facts.Parts.Any(part => part.Tier is 1 or 2);
                broken = item.IsTag(ComponentCatalog.BrokenTag); component = ComponentNative.IsComponent(item);
                machine = Contents(WorkroomMachineAssembly.Tag); crate = Contents(WorkroomCrateContents.Tag);
            }
            private string? Contents(string tag) => Item.IsTag(tag) ? Item.state.GetTag(tag).valueString ?? "" : null;
            internal bool SameIdentity => ReferenceEquals(NativeGameAccess.ExistingStore, Store) && ReferenceEquals(Store.currentClientInstance, visit) && ReferenceEquals(visit.GetClientBlueprint(), Buyer) &&
                ReferenceEquals(WorkroomDriver.Current?.Storage.State, storage) && storage?.Epoch == epoch && Store.runID == run && Store.saveSlotId == slot &&
                Item.uniqueId == uid && Item.identifier == identifier;
            internal bool SameFacts => ReferenceEquals(ComponentCatalog.Models, models) && ComputerCase.IsCase(Item) &&
                ComponentNative.IsComponent(Item) == component && Item.IsTag(ComponentCatalog.BrokenTag) == broken &&
                Contents(WorkroomMachineAssembly.Tag) == machine && Contents(WorkroomCrateContents.Tag) == crate;
        }

        private static CaseCheck? For(StoreClient buyer, GameItem item) =>
            current is { } scope && ReferenceEquals(scope.Buyer, buyer) && ReferenceEquals(scope.Item, item) ? scope : null;
        internal static bool Allowed(StoreClient buyer, GameItem item) => For(buyer, item) is { } check
            ? check.SameIdentity && (check.SameFacts ? check.Allowed : UpperBuyerTrading.IsAllowedPurchase(item))
            : UpperBuyerTrading.IsAllowedPurchase(item);
        internal static bool HasLowTier(StoreClient buyer, GameItem item) =>
            For(buyer, item) is { } check && check.SameIdentity && check.SameFacts && !item.IsTag(ComponentCatalog.BrokenTag)
                ? check.LowTier : UpperBuyerTrading.HasLowTierPurchasePart(item);

        private static bool Prefix(PlayerStore __instance, GameItem gameItem, ref bool __result, out (bool Ready, CaseCheck? Case) __state)
        {
            __state = (true, null);
            var buyer = __instance.currentClientInstance?.GetClientBlueprint();
            if (!UpperBuyerClients.IsBuyer(buyer) || gameItem == null) return true;
            if (!CaseEconomy.TryReadSaleCase(gameItem, out var evaluated))
            {
                __state = (false, null); __result = false; return false;
            }
            var allowed = UpperBuyerTrading.RefreshPurchaseEligibility(gameItem, evaluated);
            if (evaluated.HasValue)
                __state = (true, current = new CaseCheck(__instance, buyer!, gameItem, allowed, evaluated.Value));
            return true;
        }

        private static void Postfix(PlayerStore __instance, GameItem gameItem, ref bool __result, (bool Ready, CaseCheck? Case) __state)
        {
            if (!__state.Ready) { __result = false; return; }
            if (!__result) return;
            if (__state.Case is { } check)
                __result = ReferenceEquals(__instance, check.Store) && ReferenceEquals(gameItem, check.Item) &&
                    check.SameIdentity && (check.SameFacts ? check.Allowed : UpperBuyerTrading.IsAllowedPurchase(gameItem));
            else if (__instance.currentClientInstance?.GetClientBlueprint() is { } buyer && UpperBuyerClients.IsBuyer(buyer))
                __result = UpperBuyerTrading.IsAllowedPurchase(gameItem);
        }
        private static void Finalizer((bool Ready, CaseCheck? Case) __state)
        {
            if (__state.Case is { } check && ReferenceEquals(current, check)) current = check.Parent;
        }
    }

    [HarmonyPatch(typeof(GameItem), nameof(GameItem.GetNegociatedValue), new Type[] { })]
    internal static class TransactionPricePatch
    {
        private static void Prefix(GameItem __instance)
        {
            {
                var client = NativeGameAccess.ExistingStore?.currentClientInstance?.GetClientBlueprint();
                if (!UpperBuyerClients.IsBuyer(client)) return;

                if (GeneralHelper.IsItemOwned(__instance))
                {
                    // 原版 UL_TIPS 已解锁时同样使用 tips ID；只添加一次，避免双重小费。
                    // 在估价前添加，柜台报价、预算检查和最终成交价保持一致。
                    if (CanSellFilterPatch.Allowed(client!, __instance) && !__instance.IsAlreadyContainFeatureWithId("tips"))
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
        }
    }

    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.BuyItem), new[] { typeof(GameItem) })]
    internal static class RemoveStockMarkerPatch
    {
        private static void Prefix(PlayerStore __instance, GameItem item, out bool __state)
        {
            __state = item != null && item.IsTag(UpperBuyerClients.StockTag) && !GeneralHelper.IsItemOwned(item) &&
                UpperBuyerClients.IsBuyer(__instance.currentClientInstance?.GetClientBlueprint());
        }

        private static void Postfix(GameItem item, bool __state, bool __runOriginal)
        {
            if (__runOriginal && __state && GeneralHelper.IsItemOwned(item))
                item.DisableTag(UpperBuyerClients.StockTag, false);
        }
    }

    [HarmonyPatch(typeof(GameGridInventory), nameof(GameGridInventory.Expel), new[] { typeof(GameItem) })]
    private static class GalleryCounterSpace
    {
        private static void Postfix(GameGridInventory __instance, bool __result)
        {
            if (!__result || WorkroomDriver.Current is not { } driver) return;
            driver.NpcCommerce.GalleryCounterFreed(__instance);
            driver.CollectionBusiness.AyeCounterFreed(__instance);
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
            {
                var store = PlayerStore.Instance;
                var client = store?.currentClientInstance?.GetClientBlueprint();
                if (store != null && UpperBuyerClients.IsBuyer(client)) __state.StockUpperBuyer(store, client!);
            }
        }
    }
}
