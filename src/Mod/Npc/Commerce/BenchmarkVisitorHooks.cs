using System;
using HarmonyLib;
using PCExpansion.Logic.Npc;

namespace PCExpansion;

// No direct cash transfer, feature mutation, per-frame scan or alternate transaction path.
internal static class BenchmarkVisitorHooks
{
    [HarmonyPatch(typeof(StoreClientManager), nameof(StoreClientManager.GenerateClient), new Type[] { })]
    internal static class RegisterPatch
    {
        private static void Prefix() => BenchmarkVisitorClients.Register();
    }

    [HarmonyPatch(typeof(StoreClientListDict), nameof(StoreClientListDict.CreateStoreClient), new[] { typeof(string) })]
    internal static class FactoryPatch
    {
        private static bool Prefix(string identifier, ref StoreClient __result)
        {
            var id = Core.Clean(identifier);
            if (!BenchmarkVisitorRules.IsIdentity(id)) return true;
            __result = BenchmarkVisitorClients.Create(id);
            return false;
        }
    }

    [HarmonyPatch(typeof(StoreClient), nameof(StoreClient.IsClientRefusingItem), new[] { typeof(GameItem), typeof(bool) })]
    internal static class RefusalPatch
    {
        private static void Postfix(StoreClient __instance, GameItem gameItem, ref bool __result)
        {
            if (BenchmarkVisitorClients.IsVisitor(__instance))
                __result = __result || !BenchmarkVisitorClients.Allows(__instance, gameItem);
        }
    }

    [HarmonyPatch(typeof(GameItem), nameof(GameItem.GetNegociatedValue), new Type[] { })]
    internal static class PricePatch
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(GameItem __instance, ref long __result)
        {
            var client = NativeGameAccess.ExistingStore?.currentClientInstance?.GetClientBlueprint();
            if (!BenchmarkVisitorClients.IsVisitor(client) || !GeneralHelper.IsItemOwned(__instance) ||
                !BenchmarkVisitorClients.Matches(client!, __instance)) return;
            var demand = BenchmarkVisitorRules.Read(Core.Clean(client!.identifier), out _);
            // Each invocation starts with the native ordinary quote. Never store the premium on the item.
            if (!CustomerDemandRules.TryPrice(demand, __result, out var price) || price > int.MaxValue)
                throw new InvalidOperationException("专项采购报价超出原生交易范围。");
            __result = price;
        }
    }

    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.SellItem), new[] { typeof(GameItem) })]
    internal static class CommitPatch
    {
        private static void Prefix(PlayerStore __instance, GameItem item, out StoreClient? __state)
        {
            __state = null;
            var client = __instance.currentClientInstance?.GetClientBlueprint();
            if (!BenchmarkVisitorClients.IsVisitor(client)) return;
            var desk = EmporiumEntry.Instance?.backInvinvElement;
            // Rev12 SellItem omits qualification checks and caps payment to the budget. Recheck before
            // TrackItemVariety, its first side effect, to prevent short payment and repeated confirmation.
            if (!BenchmarkVisitorClients.Allows(client!, item) || !GeneralHelper.IsItemOwned(item) ||
                desk == null || !WorkroomStorage.Contains(desk, item) ||
                !__instance.CanSellThisItem(item) || item.GetNegociatedValue() > client!.GetBudget())
                throw new InvalidOperationException("跑分采购要求、物品归属或预算已变化，本次未成交。");
            __state = client;
        }

        private static void Postfix(StoreClient? __state, GameItem item, bool __runOriginal)
        {
            if (!__runOriginal || __state == null) return;
            if (GeneralHelper.IsItemOwned(item))
                throw new InvalidOperationException("跑分交易返回后物品仍归玩家，未确认成交完成。");
            __state.isBusinessComplete = true;
        }
    }

    [HarmonyPatch(typeof(StoreClientInstance), nameof(StoreClientInstance.IsClientBusinessDone), new[] { typeof(StoreClientInstance) })]
    internal static class BusinessDonePatch
    {
        private static void Postfix(StoreClientInstance currentInstance, ref bool __result)
        {
            var client = currentInstance?.GetClientBlueprint();
            if (BenchmarkVisitorClients.IsVisitor(client)) __result = client!.isBusinessComplete;
        }
    }

    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.SellAllItemFromTable), new Type[] { })]
    internal static class BulkSalePatch
    {
        private static bool Prefix(PlayerStore __instance)
        {
            if (!BenchmarkVisitorClients.IsVisitor(__instance.currentClientInstance?.GetClientBlueprint())) return true;
            __instance.SellItemFromTable();
            return false;
        }
    }
}
