using System;
using HarmonyLib;

namespace PCExpansion;

/// <summary>Native assembler callbacks use the commerce instance captured by that original call.</summary>
internal static class AssemblerHooks
{
    internal sealed class PhoneCallReceipt
    {
        internal readonly NpcCommerceRuntime Runtime;
        internal readonly PlayerStore Owner;
        internal readonly string Run;
        internal readonly int Slot;
        internal readonly PhoneUIManager Phone;
        internal readonly StorePhoneClient Contact;
        internal readonly DialoguePhoneUIManager Manager;
        internal readonly int Epoch;
        internal PhoneCallReceipt(NpcCommerceRuntime runtime, PlayerStore owner, string run, int slot,
            PhoneUIManager phone, StorePhoneClient contact, DialoguePhoneUIManager manager, int epoch)
        { Runtime = runtime; Owner = owner; Run = run; Slot = slot; Phone = phone; Contact = contact; Manager = manager; Epoch = epoch; }
    }

    [HarmonyPatch(typeof(StoreClientManager), nameof(StoreClientManager.GenerateClient), new Type[] { })]
    internal static class SpawnWeightPatch
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix() => AssemblerClients.RegisterSpawnWeight();
    }
    [HarmonyPatch(typeof(StoreClientManager), nameof(StoreClientManager.GenerateClient), new Type[] { })]
    internal static class FridaySchedulePatch
    {
        private static void Prefix(out NpcCommerceRuntime? __state) => __state = WorkroomDriver.Current?.NpcCommerce;
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(StoreClientManager __instance, NpcCommerceRuntime? __state)
        {
            var store = PlayerStore.Instance;
            if (store != null) __state?.ArrangeLowerAssembler(store, __instance);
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
                if (store == null || client == null) return;
                __state.RecordLowerAssemblerArrival(store);
                if (AssemblerClients.IsAssembler(client)) __state.StockAssembler(store, client);
                BusinessRuntime.Wake();
            }
            catch (Exception ex) { Core.Log?.Warning("恢复装机佬到场经营失败：" + ex); }
        }
    }

    [HarmonyPatch(typeof(StoreClientListDict), nameof(StoreClientListDict.CreateStoreClient), new[] { typeof(string) })]
    internal static class LowerRestorePatch
    {
        private static bool Prefix(string identifier, ref StoreClient __result)
        {
            if (Core.Clean(identifier) != AssemblerClients.LowerId) return true;
            try { __result = AssemblerClients.CreateLowerLevelAssembler(); return false; }
            catch (Exception ex) { Core.Log?.Error("恢复下层装机佬失败：" + ex); return true; }
        }
    }
    [HarmonyPatch(typeof(StoreClientListDict), nameof(StoreClientListDict.CreateStoreClient), new[] { typeof(string) })]
    internal static class PhoneRestorePatch
    {
        private static bool Prefix(string identifier, ref StoreClient __result)
        {
            if (Core.Clean(identifier) != AssemblerClients.PhoneId) return true;
            try { __result = AssemblerClients.CreatePhoneAssembler(); return false; }
            catch (Exception ex) { Core.Log?.Error("恢复电话装机佬失败：" + ex); return true; }
        }
    }

    [HarmonyPatch(typeof(GeneralHelper), nameof(GeneralHelper.SetItemOwned), new[] { typeof(GameItem), typeof(bool) })]
    internal static class CardOwnershipPatch
    {
        private static void Postfix(GameItem __0, bool __1)
        {
            var store = PlayerStore.Instance;
            if (__1 && NpcItemDefinitions.IsContactCard(__0) && store != null)
                WorkroomDriver.Current?.NpcCommerce.HasAssemblerContact(store);
        }
    }
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.OnItemBought), new[] { typeof(GameItem), typeof(int) })]
    internal static class CardPurchasePatch
    {
        private static void Postfix(PlayerStore __instance, GameItem gameItem)
        {
            if (NpcItemDefinitions.IsContactCard(gameItem)) WorkroomDriver.Current?.NpcCommerce.UnlockAssemblerContact(__instance);
        }
    }

    [HarmonyPatch(typeof(StorePhoneClient), nameof(StorePhoneClient.InitPhoneClientDict), new Type[] { })]
    internal static class PhoneClientRegistrationPatch
    {
        private static void Postfix(ref System.Collections.Generic.Dictionary<long, StorePhoneClient> __result)
        {
            try { AssemblerClients.EnsurePhoneContact(__result); }
            catch (Exception ex) { Core.Log?.Error("注册 0504 电话联系人失败：" + ex); }
        }
    }
    [HarmonyPatch(typeof(StorePhoneClient), nameof(StorePhoneClient.GetCallDialog), new Type[] { })]
    internal static class PhoneDialogPatch
    {
        private static bool Prefix(StorePhoneClient __instance, ref Dialogue __result)
        {
            if (!AssemblerClients.IsPhoneContact(__instance)) return true;
            __result = AssemblerClients.GetCallDialog(__instance); return false;
        }
    }
    [HarmonyPatch(typeof(StorePhoneClient), nameof(StorePhoneClient.GetLocalizedDisplayName), new Type[] { })]
    internal static class PhoneNamePatch
    {
        private static bool Prefix(StorePhoneClient __instance, ref string __result)
        {
            if (!AssemblerClients.IsPhoneContact(__instance)) return true;
            __result = LanguageText.Get("text.e419ca83983b"); return false;
        }
    }
    [HarmonyPatch(typeof(LocHelper), nameof(LocHelper.GetLocalizedClientName), new[] { typeof(string) })]
    internal static class PhoneClientReportNamePatch
    {
        private static bool Prefix(string key, ref string __result)
        {
            if (Core.Clean(key) != AssemblerClients.PhoneId && Core.Clean(key) != LuoxiStoryRuntime.Id) return true;
            __result = LanguageText.Get("text.e419ca83983b"); return false;
        }
    }
    [HarmonyPatch(typeof(StorePhoneClient), nameof(StorePhoneClient.ShownInPhoneBook), new Type[] { })]
    internal static class PhoneBookCardGatePatch
    {
        private static void Postfix(StorePhoneClient __instance, ref bool __result)
        {
            if (!AssemblerClients.IsPhoneContact(__instance)) return;
            var store = PlayerStore.Instance;
            __result = store != null && WorkroomDriver.Current?.NpcCommerce.HasAssemblerContact(store) == true;
        }
    }
    [HarmonyPatch(typeof(StorePhoneClient), nameof(StorePhoneClient.IsPhoneClientAtStore), new[] { typeof(long) })]
    internal static class PhoneVisitCheckPatch
    {
        private static bool Prefix(long number, ref bool __result)
        {
            if (number != AssemblerClients.PhoneNumber) return true;
            var store = PlayerStore.Instance;
            __result = store != null && WorkroomDriver.Current?.NpcCommerce.IsAssemblerAlreadyAtStore(store) == true;
            return false;
        }
    }
    [HarmonyPatch(typeof(PhoneUIManager), nameof(PhoneUIManager.WillAnswerCall), new[] { typeof(long) })]
    internal static class PhoneCardDialGatePatch
    {
        private static bool Prefix(long number, ref bool __result)
        {
            if (number != AssemblerClients.PhoneNumber) return true;
            var store = PlayerStore.Instance;
            if (store != null && WorkroomDriver.Current?.NpcCommerce.HasAssemblerContact(store) == true) return true;
            __result = false; return false;
        }
    }
    [HarmonyPatch(typeof(PhoneUIManager), nameof(PhoneUIManager.StartPhoneDialog), new[] { typeof(long) })]
    internal static class PhoneCallPatch
    {
        private static bool Prefix(PhoneUIManager __instance, long currentNumber, out PhoneCallReceipt? __state)
        {
            __state = null;
            if (currentNumber != AssemblerClients.PhoneNumber) return true;
            var runtime = WorkroomDriver.Current?.NpcCommerce;
            var store = PlayerStore.Instance;
            if (store == null || runtime?.HasAssemblerContact(store) != true)
            {
                OperationNotices.Show(LanguageText.Get("text.34ccec0329de")); return false;
            }
            __state = runtime.BeginAssemblerPhone(__instance, currentNumber);
            return true;
        }
        private static void Postfix(bool __runOriginal, PhoneCallReceipt? __state)
        { if (__state != null) __state.Runtime.FinishAssemblerPhone(__state, __runOriginal); }
    }

    [HarmonyPatch(typeof(DialogUIManager), nameof(DialogUIManager.StartDialogue), new[] { typeof(Dialogue), typeof(bool) })]
    internal static class DeliveryDialogueStartPatch
    {
        private static void Prefix(Dialogue __0) => WorkroomDriver.Current?.ServerOrders.ConfigureDeliveryGreeting(__0);
    }
    [HarmonyPatch(typeof(StoreClient), nameof(StoreClient.IsClientBuyingThisItem), new[] { typeof(GameItem) })]
    internal static class PurchaseFilterPatch
    {
        private static void Postfix(StoreClient __instance, GameItem gameItem, ref bool __result)
        {
            try
            {
                if (!AssemblerClients.IsAssembler(__instance)) return;
                __result = AssemblerTrading.IsAllowedFor(__instance, gameItem);
                // 摆货流程在拒收检查之前读取此对白；按当前物品刷新，避免沿用上一件的原因。
                if (!__result && !AssemblerClients.IsPhoneAssembler(__instance) && gameItem != null && ComputerCase.IsCase(gameItem) &&
                    CaseEconomy.MachineLabel(gameItem) == "刀把机")
                {
                    __instance.placedWrongItemWhenSellingToDialogue = new Dialogue()
                        .SetText(__instance.displayName, LanguageText.Get("npc.refusal.lower.bottleneck"));
                }
                else if (!__result)
                {
                    __instance.placedWrongItemWhenSellingToDialogue = AssemblerTrading.RefusalDialogue(__instance, gameItem);
                }
            }
            catch (Exception ex) { Core.Log?.Warning("电脑收购资格判断失败：" + ex.Message); }
        }
    }

    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.PlacedItemForSelling), new[] { typeof(GameItem) })]
    internal static class PurchaseDiagnosticsPatch
    {
        private static bool Prefix(PlayerStore __instance, GameItem targetItem, out string? __state)
        {
            __state = null;
            var client = __instance.currentClientInstance?.GetClientBlueprint();
            if (!AssemblerClients.IsAssembler(client) || targetItem == null) return true;
            if (!CaseEconomy.TryEvaluateForSale(targetItem)) return false;
            try
            {
                AssemblerTrading.RefreshPurchaseEligibility(targetItem);
                var reason = AssemblerTrading.PurchaseRefusalReason(targetItem, AssemblerClients.IsPhoneAssembler(client));
                if (reason == "刀把机")
                    __state = "npc.refusal.lower.bottleneck";
                Core.Debug("[深空装机] 装机佬收购检查：" + Core.Clean(targetItem.identifier) +
                    "，资格=" + (reason ?? "符合") +
                    "，原版收购标签=" + targetItem.IsTag(AssemblerClients.PurchaseTag) +
                    "，剩余预算=" + client!.GetBudget() +
                    "，机型=" + (ComputerCase.IsCase(targetItem) ? CaseEconomy.MachineLabel(targetItem) ?? "无" : "散件"));
            }
            catch (Exception ex) { Core.Log?.Warning("装机佬收购诊断失败：" + ex.Message); }
            return true;
        }

        private static void Postfix(PlayerStore __instance, GameItem targetItem, string? __state)
        {
            if (__state == null) return;
            try
            {
                var client = __instance.currentClientInstance?.GetClientBlueprint();
                if (!AssemblerClients.IsAssembler(client) || client!.clientIntent != StoreClient.ClientIntent.SELLNBUY) return;
                var dialogue = new Dialogue().SetText(client.displayName, LanguageText.Get(__state));
                var shown = DialogUIManager.Instance?.StartDialogue(dialogue, true) == true;
                Core.Debug("[电脑拒收对白] " + Core.Clean(targetItem.identifier) + "，" + __state + "，已显示=" + shown);
            }
            catch (Exception ex) { Core.Log?.Warning("装机佬拒收对白显示失败：" + ex.Message); }
        }
    }

    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.CanSellThisItem), new[] { typeof(GameItem), typeof(System.Boolean) })]
    internal static class NativeSaleEligibilityPatch
    {
        private static bool Prefix(PlayerStore __instance, GameItem gameItem, ref bool __result, out bool __state)
        {
            __state = true;
            if (!AssemblerClients.IsAssembler(__instance.currentClientInstance?.GetClientBlueprint()) || gameItem == null) return true;
            if (!CaseEconomy.TryEvaluateForSale(gameItem))
            {
                __state = false;
                __result = false;
                return false;
            }
            AssemblerTrading.RefreshPurchaseEligibility(gameItem);
            return true;
        }

        private static void Postfix(PlayerStore __instance, GameItem gameItem, ref bool __result, bool __state)
        {
            if (!__state) { __result = false; return; }
            try
            {
                var client = __instance.currentClientInstance?.GetClientBlueprint();
                if (!AssemblerClients.IsAssembler(client) || gameItem == null) return;
                __result = AssemblerTrading.IsAllowedFor(client, gameItem) && __result;
            }
            catch (Exception ex) { Core.Log?.Warning("装机佬成交资格诊断失败：" + ex.Message); }
        }
    }

    [HarmonyPatch(typeof(StoreClient), nameof(StoreClient.IsClientRefusingItem))]
    internal static class RefusalFilterPatch
    {
        private static void Postfix(StoreClient __instance, GameItem gameItem, ref bool __result)
        {
            try
            {
                if (!AssemblerClients.IsAssembler(__instance)) return;
                __result = !AssemblerTrading.IsAllowedFor(__instance, gameItem);
                if (__result) __instance.placedWrongItemWhenSellingToDialogue = AssemblerTrading.RefusalDialogue(__instance, gameItem);
            }
            catch (Exception ex) { Core.Log?.Warning("电脑拒收规则判断失败：" + ex.Message); }
        }
    }

    [HarmonyPatch(typeof(StoreReputation), nameof(StoreReputation.OnItemTraded), new[] { typeof(System.String), typeof(System.Int32), typeof(System.Int32), typeof(StoreClient), typeof(System.Boolean), typeof(GameItem) })]
    internal static class TradeReputationPatch
    {
        // 保留原版交易声望结算，只把装机佬这笔交易归入原版下城区声望。
        private static void Prefix(ref string factionId, StoreClient storeClient)
        {
            try
            {
                if (AssemblerClients.IsAssembler(storeClient)) factionId = StoreClient.FACTION_LOWER;
            }
            catch (Exception ex)
            {
                Core.Log?.Warning("装机佬交易声望路由失败：" + ex.Message);
            }
        }
    }

    [HarmonyPatch(typeof(StoreClient), nameof(StoreClient.HasBudgetLeftToBuy), new[] { typeof(GameItem) })]
    internal static class BudgetFilterPatch
    {
        private static void Postfix(StoreClient __instance, GameItem gameItem, ref bool __result)
        {
            try
            {
                if (AssemblerClients.IsAssembler(__instance) && !AssemblerTrading.IsAllowedFor(__instance, gameItem)) __result = false;
            }
            catch (Exception ex) { Core.Log?.Warning("电脑收购预算判断失败：" + ex.Message); }
        }
    }

    [HarmonyPatch(typeof(ShowcaseHelper), nameof(ShowcaseHelper.GetDisplayCaseType), new Type[] { })]
    internal static class ShowcaseCandidatePatch
    {
        private static void Postfix(ref System.Collections.Generic.List<string> __result)
        {
            try
            {
                var items = EmporiumEntry.Instance?.showcaseElement?.childItems;
                if (__result == null || items == null) return;
                foreach (var type in __result)
                    if (Core.Clean(type) == AssemblerClients.ShowcaseType) return;
                foreach (var item in items)
                {
                    if (!AssemblerTrading.IsEligibleShowcaseItem(item)) continue;
                    __result.Add(AssemblerClients.ShowcaseType);
                    return;
                }
            }
            catch (Exception ex) { Core.Log?.Warning("加入下层装机佬展示窗候选失败：" + ex.Message); }
        }
    }

    [HarmonyPatch(typeof(ShowcaseHelper), nameof(ShowcaseHelper.CreateClientByStockType), new[] { typeof(System.String) })]
    internal static class ShowcaseClientFactoryPatch
    {
        private static bool Prefix(string type, ref string __result)
        {
            if (Core.Clean(type) != AssemblerClients.ShowcaseType) return true;
            // LowerRestorePatch 同时负责原生橱窗工厂与存档恢复。
            __result = AssemblerClients.LowerId;
            return false;
        }
    }

    [HarmonyPatch(typeof(TypeHelper), nameof(TypeHelper.GetTypeDisplayName), new[] { typeof(System.String) })]
    internal static class ShowcaseNamePatch
    {
        private static bool Prefix(string __0, ref string __result)
        {
            if (Core.Clean(__0) != AssemblerClients.ShowcaseType) return true;
            __result = LanguageText.Get("showcase.lower_assembler.reason");
            return false;
        }
    }

    [HarmonyPatch(typeof(TypeHelper), nameof(TypeHelper.GetTypeColor), new[] { typeof(System.String) })]
    internal static class ShowcaseColorPatch
    {
        private static bool Prefix(string __0, ref UnityEngine.Color __result)
        {
            if (Core.Clean(__0) != AssemblerClients.ShowcaseType) return true;
            __result = new UnityEngine.Color(0.34f, 0.65f, 0.34f, 1f);
            return false;
        }
    }
}
