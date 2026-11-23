using System;
using HarmonyLib;
using PCExpansion.Logic.Npc;

namespace PCExpansion;

/// <summary>Event-only native integration. Ordinary prices, negotiation and money movement remain native.</summary>
internal static class RepairVisitorHooks
{
    [HarmonyPatch(typeof(StoreClientManager), nameof(StoreClientManager.GenerateClient), new Type[] { })]
    internal static class RegisterPatch
    {
        private static void Prefix() => RepairVisitorClients.Register();
    }

    [HarmonyPatch(typeof(StoreClientListDict), nameof(StoreClientListDict.CreateStoreClient), new[] { typeof(string) })]
    internal static class FactoryPatch
    {
        private static bool Prefix(string identifier, ref StoreClient __result)
        {
            var id = Core.Clean(identifier);
            if (!RepairVisitorRules.IsIdentity(id)) return true;
            __result = RepairVisitorClients.Create(id);
            return false;
        }
    }

    [HarmonyPatch(typeof(StoreUIManager), nameof(StoreUIManager.OnNextClientArrived), new Type[] { })]
    internal static class ArrivalPatch
    {
        private static void Prefix(out NpcCommerceRuntime? __state) => __state = WorkroomDriver.Current?.NpcCommerce;
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(bool __runOriginal, NpcCommerceRuntime? __state)
        {
            if (!__runOriginal || __state == null) return;
            var store = NativeGameAccess.ExistingStore;
            var client = store?.currentClientInstance?.GetClientBlueprint();
            if (store != null && store.isClientArrived && RepairVisitorClients.IsVisitor(client))
                RepairVisitorClients.Stock(__state, store, client!);
        }
    }

    [HarmonyPatch(typeof(StoreClient), nameof(StoreClient.IsClientRefusingItem), new[] { typeof(GameItem), typeof(bool) })]
    internal static class RefusalPatch
    {
        private static void Postfix(StoreClient __instance, GameItem gameItem, ref bool __result)
        {
            if (RepairVisitorClients.IsVisitor(__instance))
                __result = __result || !RepairVisitorClients.Allows(__instance, gameItem);
        }
    }

    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.SellItem), new[] { typeof(GameItem) })]
    internal static class CommitPatch
    {
        private static void Prefix(PlayerStore __instance, GameItem item, out StoreClient? __state)
        {
            __state = null;
            var client = __instance.currentClientInstance?.GetClientBlueprint();
            if (!RepairVisitorClients.IsVisitor(client)) return;
            // Rev12 SellItem does not itself recheck buyer eligibility. Reject before its first
            // side effect (TrackItemVariety), including direct calls and duplicate confirmation.
            var desk = EmporiumEntry.Instance?.backInvinvElement;
            if (!RepairVisitorClients.Allows(client!, item) || !GeneralHelper.IsItemOwned(item) ||
                desk == null || !WorkroomStorage.Contains(desk, item))
                throw new InvalidOperationException("维修客交易物品或需求已变化，本次未成交。");
            __state = client;
        }

        private static void Postfix(GameItem item, StoreClient? __state, bool __runOriginal)
        {
            // TrackItemVariety runs before payment and therefore is not a success receipt.
            // Only a returned native sale with ownership transferred completes this visit.
            if (!__runOriginal || __state == null || GeneralHelper.IsItemOwned(item)) return;
            __state.AddTag(RepairVisitorClients.PurchasedTag);
            if (!__state.isBusinessComplete) __state.CompleteBusiness();
        }
    }

    [HarmonyPatch(typeof(StoreClientInstance), nameof(StoreClientInstance.IsClientBusinessDone),
        new[] { typeof(StoreClientInstance) })]
    internal static class BusinessDonePatch
    {
        private static void Postfix(StoreClientInstance currentInstance, ref bool __result)
        {
            var client = currentInstance.GetClientBlueprint();
            if (RepairVisitorClients.IsVisitor(client))
                __result = client.IsTag(RepairVisitorClients.PurchasedTag);
            // Keep SELLNBUY intent intact: buying the broken part alone must not end the visit.
            // OnDealAccepted now chooses the native allDoneDialogue and its dismissal action.
        }
    }

    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.SellAllItemFromTable), new Type[] { })]
    internal static class BulkSalePatch
    {
        // Rev12 bulk sale bypasses SellItem and buyer callbacks. This visitor needs exactly one
        // item: route the bulk button through the ordinary selected-item transaction instead.
        private static bool Prefix(PlayerStore __instance)
        {
            if (!RepairVisitorClients.IsVisitor(__instance.currentClientInstance?.GetClientBlueprint())) return true;
            __instance.SellItemFromTable();
            return false;
        }
    }
}
