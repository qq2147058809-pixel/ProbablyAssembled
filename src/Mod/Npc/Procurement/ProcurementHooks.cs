using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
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
        private static bool settlementSupported = true;
        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(PlayerStore __instance, GameItem item, bool __runOriginal, out ProcurementRuntime.SaleCall? __state)
        {
            __state = null;
            if (!__runOriginal) return true;
            if (!settlementSupported && ProcurementVisitors.IsBuyer(__instance.currentClientInstance?.GetClientBlueprint())) return false;
            return WorkroomDriver.Current?.Procurement.BeginSale(__instance, item, out __state) ?? true;
        }
        // The native quote is Int64. Observe it before SellItem narrows it and debits
        // the buyer or credits the player. Preserve the native accumulator on approval.
        [HarmonyPriority(Priority.First)]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var code = instructions.ToList();
            var price = AccessTools.Method(typeof(GameItem), nameof(GameItem.GetNegociatedValue), Type.EmptyTypes);
            var at = code.FindIndex(i => i.Calls(price));
            if (at < 2 || at + 2 >= code.Count || code[at - 2].opcode != OpCodes.Ldloc_1 || code[at - 1].opcode != OpCodes.Ldarg_1 ||
                code[at + 1].opcode != OpCodes.Conv_I4 || code[at + 2].opcode != OpCodes.Add || code.Count(i => i.Calls(price)) != 1)
            {
                settlementSupported = false;
                return PatchCompatibility.Keep(code, "procurement sale settlement");
            }
            var sold = AccessTools.Method(typeof(PlayerStore), "PerformOnSoldCheck", new[] { typeof(GameItem), typeof(StoreClient) });
            var check = code.FindIndex(i => i.Calls(sold));
            if (check < 3 || check + 5 != at || code.Count(i => i.Calls(sold)) != 1 ||
                code[check - 3].opcode != OpCodes.Ldarg_0 || code[check - 2].opcode != OpCodes.Ldarg_1 ||
                code[check - 1].opcode != OpCodes.Ldloc_0 || code[check + 1].opcode != OpCodes.Ldc_I4_0 ||
                code[check + 2].opcode != OpCodes.Stloc_1 || at + 4 >= code.Count || code[at + 3].opcode != OpCodes.Stloc_1)
            {
                settlementSupported = false;
                return PatchCompatibility.Keep(code, "procurement sale settlement");
            }

            // The contraband check can itself quote the item. For procurement, run it
            // after cash and budget are settled, before native tracking consumes the item.
            var cash = AccessTools.Field(typeof(PlayerStore), nameof(PlayerStore.playerCash));
            var credit = code.FindIndex(i => i.opcode == OpCodes.Stfld && Equals(i.operand, cash));
            if (credit <= at + 3 || credit + 1 >= code.Count || code.Count(i => i.opcode == OpCodes.Stfld && Equals(i.operand, cash)) != 1)
            {
                settlementSupported = false;
                return PatchCompatibility.Keep(code, "procurement sale settlement");
            }
            settlementSupported = true;
            var isBuyer = AccessTools.Method(typeof(ProcurementVisitors), nameof(ProcurementVisitors.IsBuyer));
            var procurement = generator.DeclareLocal(typeof(bool));
            var priceStart = generator.DefineLabel();
            var soldStart = generator.DefineLabel();
            var settlement = generator.DefineLabel();
            var dispatch = new CodeInstruction(OpCodes.Ldloc_0).MoveLabelsFrom(code[check - 3]);
            code[check - 3].labels.Add(soldStart);
            code[check + 1].labels.Add(priceStart);
            code[credit + 1].labels.Add(settlement);
            code.InsertRange(credit + 1, new[] { new CodeInstruction(OpCodes.Ldloc, procurement), new CodeInstruction(OpCodes.Brtrue, soldStart) });
            var approved = generator.DefineLabel();
            code[at + 1].labels.Add(approved);
            code.InsertRange(at + 1, new[] {
                new CodeInstruction(OpCodes.Dup), new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldloc_0),
                new CodeInstruction(OpCodes.Ldarg_1), new CodeInstruction(OpCodes.Ldloc, procurement), CodeInstruction.Call(typeof(Sell), nameof(AllowPrice)),
                new CodeInstruction(OpCodes.Brtrue, approved), new CodeInstruction(OpCodes.Pop), new CodeInstruction(OpCodes.Pop),
                new CodeInstruction(OpCodes.Ret)
            });
            code.InsertRange(check + 1, new[] { new CodeInstruction(OpCodes.Ldloc, procurement), new CodeInstruction(OpCodes.Brtrue, settlement) });
            code.InsertRange(check - 3, new[] { dispatch, new CodeInstruction(OpCodes.Call, isBuyer),
                new CodeInstruction(OpCodes.Dup), new CodeInstruction(OpCodes.Stloc, procurement), new CodeInstruction(OpCodes.Brtrue, priceStart) });
            return code;
        }
        private static bool AllowPrice(long quoted, PlayerStore owner, StoreClient buyer, GameItem item, bool procurement) =>
            !procurement || WorkroomDriver.Current?.Procurement.AcceptNativeQuote(owner, buyer, item, quoted) == true;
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
    {
        private static bool batchSupported = true;
        private static bool Prefix() => batchSupported || !ProcurementVisitors.IsBuyer(NativeGameAccess.ExistingStore?.currentClientInstance?.GetClientBlueprint());
        private static bool Begin(List<GameItem> items, out Func<bool>? current)
        {
            current = null;
            var buyer = NativeGameAccess.ExistingStore?.currentClientInstance?.GetClientBlueprint();
            if (!ProcurementVisitors.IsBuyer(buyer)) return true;
            var runtime = WorkroomDriver.Current?.Procurement;
            if (runtime == null) return false;
            current = runtime.BindBatch(buyer!);
            return current != null && runtime.ValidateBatch(items) && current();
        }

        private static bool StillCurrent(Func<bool>? current) => current == null || current();

        // SellItem returns void. The native batch increments its success count unconditionally.
        // For procurement only, let the receipt for this original decide whether to count it.
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var code = instructions.ToList();
            var sell = AccessTools.Method(typeof(PlayerStore), nameof(PlayerStore.SellItem), new[] { typeof(GameItem) });
            var at = code.FindIndex(op => op.Calls(sell));
            if (at < 0 || at + 5 >= code.Count || code.Count(op => op.Calls(sell)) != 1 ||
                code[at + 1].opcode != OpCodes.Ldloc_0 || code[at + 2].opcode != OpCodes.Ldc_I4_1 ||
                code[at + 3].opcode != OpCodes.Add || code[at + 4].opcode != OpCodes.Stloc_0)
            {
                batchSupported = false;
                return PatchCompatibility.Keep(code, "procurement batch sale");
            }
            var loop = at + 9;
            if (loop + 2 >= code.Count || code[loop].opcode != OpCodes.Ldloc_3 ||
                code[loop + 1].opcode != OpCodes.Ldc_I4_0 || code[loop].labels.Count == 0)
            {
                batchSupported = false;
                return PatchCompatibility.Keep(code, "procurement batch sale");
            }
            batchSupported = true;
            var current = generator.DeclareLocal(typeof(Func<bool>));
            var proceed = generator.DefineLabel();
            var loopGuard = new CodeInstruction(OpCodes.Ldloc, current).MoveLabelsFrom(code[loop]);
            code[loop].labels.Add(proceed);
            code.InsertRange(loop, new[] { loopGuard, CodeInstruction.Call(typeof(Batch), nameof(StillCurrent)),
                new CodeInstruction(OpCodes.Brtrue, proceed), new CodeInstruction(OpCodes.Ret) });
            var nextItem = generator.DefineLabel();
            code[at + 5].labels.Add(nextItem);
            code[at].opcode = OpCodes.Call;
            code[at].operand = AccessTools.Method(typeof(Batch), nameof(SellAndCount));
            code.Insert(at + 1, new CodeInstruction(OpCodes.Brfalse, nextItem));
            code.Insert(at, new CodeInstruction(OpCodes.Ldloc, current).MoveLabelsFrom(code[at]));
            var admitted = generator.DefineLabel();
            code[0].labels.Add(admitted);
            code.InsertRange(0, new[] { new CodeInstruction(OpCodes.Ldarg_1), new CodeInstruction(OpCodes.Ldloca, current),
                CodeInstruction.Call(typeof(Batch), nameof(Begin)), new CodeInstruction(OpCodes.Brtrue, admitted), new CodeInstruction(OpCodes.Ret) });
            return code;
        }

        private static bool SellAndCount(PlayerStore owner, GameItem item, Func<bool>? current)
        {
            if (!StillCurrent(current)) return false;
            var buyer = owner.currentClientInstance?.GetClientBlueprint();
            if (ProcurementVisitors.IsBuyer(buyer))
                return WorkroomDriver.Current?.Procurement.SellBatchItem(owner, buyer!, item) == true;
            owner.SellItem(item);
            return true;
        }
    }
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
