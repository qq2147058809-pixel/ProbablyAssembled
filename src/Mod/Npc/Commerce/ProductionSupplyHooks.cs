using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace PCExpansion;

internal static class ProductionSupplyHooks
{
    [HarmonyPatch(typeof(StoreClientListDict), nameof(StoreClientListDict.CreateStoreClient), new[] { typeof(string) })]
    internal static class Factory
    {
        private static bool Prefix(string identifier, ref StoreClient __result)
        {
            if (identifier != ProductionSupplyVisitors.MaterialsId && identifier != ProductionSupplyVisitors.DiesId) return true;
            __result = ProductionSupplyVisitors.Create(identifier == ProductionSupplyVisitors.MaterialsId
                ? ProductionSupplyChannel.Materials : ProductionSupplyChannel.Dies); return false;
        }
    }
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.OnShutterOpened), new Type[] { })]
    internal static class OpenDay
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(PlayerStore __instance) =>
            NpcSupplyHooks.RunOpeningTask("生产供货", () => WorkroomDriver.Current?.ProductionSupplies.OnShutterOpened(__instance));
    }
    [HarmonyPatch]
    internal static class World
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(StoreUIManager), nameof(StoreUIManager.OnNextClientArrived), Type.EmptyTypes);
            yield return AccessTools.DeclaredMethod(typeof(PlayerStore), "DismissCurrentClient", new[] { typeof(bool), typeof(bool), typeof(bool) });
            yield return AccessTools.DeclaredMethod(typeof(StoreClientMono), "OnArrived", Type.EmptyTypes);
        }
        private static void Postfix()
        {
            var owner = NativeGameAccess.ExistingStore;
            if (owner != null) WorkroomDriver.Current?.ProductionSupplies.WorldChanged(owner);
        }
    }
    [HarmonyPatch(typeof(StoreClientInstance), nameof(StoreClientInstance.IsClientBusinessDone), new[] { typeof(StoreClientInstance) })]
    internal static class BusinessDone
    {
        private static void Postfix(StoreClientInstance __0, ref bool __result)
        {
            if (__result && __0.GetClientBlueprint() is { } visitor && ProductionSupplyVisitors.IsSupplier(visitor) &&
                WorkroomDriver.Current?.ProductionSupplies.HasUnpostedStock(visitor) == true)
                __result = false;
        }
    }
    [HarmonyPatch(typeof(GameGridInventory), nameof(GameGridInventory.Expel), new[] { typeof(GameItem) })]
    internal static class CounterSpace
    {
        private static void Postfix(GameGridInventory __instance, bool __result)
        {
            if (__result) WorkroomDriver.Current?.ProductionSupplies.CounterChanged(__instance);
        }
    }
    [HarmonyPatch(typeof(GameItem), nameof(GameItem.GetSplitItem))]
    internal static class Split
    {
        private static void Prefix(GameItem __instance, int requestedAmount, out ProductionSupplyRuntime.SplitToken? __state) =>
            __state = WorkroomDriver.Current?.ProductionSupplies.BeginSplit(__instance, requestedAmount);
        private static void Postfix(GameItem __result, ProductionSupplyRuntime.SplitToken? __state)
        { if (__state != null) __state.Runtime.FinishSplit(__state, __result); }
    }
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.BuyItem))]
    internal static class Buy
    {
        [HarmonyPriority(Priority.Last)]
        private static void Prefix(PlayerStore __instance, bool __runOriginal, out ProductionSupplyRuntime.PurchaseCall? __state) =>
            __state = __runOriginal ? WorkroomDriver.Current?.ProductionSupplies.BeginPurchase(__instance, false) : null;
        private static void Postfix(bool __runOriginal, ProductionSupplyRuntime.PurchaseCall? __state)
        { if (__state != null) __state.Returned = __runOriginal; }
        private static Exception? Finalizer(Exception? __exception, ProductionSupplyRuntime.PurchaseCall? __state) => Finish(__state, __exception);
    }
    [HarmonyPatch(typeof(NegociationUIManager), nameof(NegociationUIManager.OnWholesaleClick))]
    internal static class Wholesale
    {
        // Each invocation gets an IL local, so a nested click can never borrow another slot's seller.
        private sealed class SupplierVisit
        {
            private readonly PlayerStore store;
            private readonly StoreClientInstance visit;
            private readonly StoreClient seller;
            private readonly string run;
            private readonly int slot;

            private SupplierVisit(PlayerStore store, StoreClientInstance visit, StoreClient seller)
            {
                this.store = store; this.visit = visit; this.seller = seller;
                run = store.runID; slot = store.saveSlotId;
            }

            internal static SupplierVisit? Capture()
            {
                var store = NativeGameAccess.ExistingStore;
                var visit = store?.currentClientInstance;
                var seller = visit?.GetClientBlueprint();
                return ProductionSupplyVisitors.IsSupplier(seller) ? new SupplierVisit(store!, visit!, seller!) : null;
            }

            internal static bool MayContinue(SupplierVisit? origin) => origin == null ||
                ReferenceEquals(NativeGameAccess.ExistingStore, origin.store) && origin.store.runID == origin.run &&
                origin.store.saveSlotId == origin.slot && ReferenceEquals(origin.store.currentClientInstance, origin.visit) &&
                ReferenceEquals(origin.visit.GetClientBlueprint(), origin.seller);
        }

        // The gallery's Last-priority transpiler recognizes the original quote/debit sequence.
        // Run afterwards; both its checked and its ordinary branch still reach the native cash field.
        [HarmonyPriority(Priority.Last - 2)]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var code = instructions.ToList();
            var swap = AccessTools.Method(typeof(EmporiumEntry), nameof(EmporiumEntry.SwapInv));
            var cash = AccessTools.Field(typeof(PlayerStore), nameof(PlayerStore.playerCash));
            var moved = code.FindIndex(op => op.Calls(swap));
            var debit = code.FindIndex(op => op.StoresField(cash));
            if (moved < 0 || debit <= moved || debit != code.FindLastIndex(op => op.StoresField(cash)))
                return PatchCompatibility.Keep(code, "supplier wholesale visit guard");

            var origin = generator.DeclareLocal(typeof(SupplierVisit));
            var proceed = AccessTools.Method(typeof(SupplierVisit), nameof(SupplierVisit.MayContinue));
            var writeCash = generator.DefineLabel();
            var continueQuote = generator.DefineLabel();
            code[debit].labels.Add(writeCash);
            code.InsertRange(debit, new[] {
                new CodeInstruction(OpCodes.Ldloc, origin), new CodeInstruction(OpCodes.Call, proceed),
                new CodeInstruction(OpCodes.Brtrue, writeCash),
                // The pending store and proposed new balance are still on the evaluation stack.
                new CodeInstruction(OpCodes.Pop), new CodeInstruction(OpCodes.Pop), new CodeInstruction(OpCodes.Ret)
            });
            code[moved + 1].labels.Add(continueQuote);
            code.InsertRange(moved + 1, new[] {
                new CodeInstruction(OpCodes.Ldloc, origin), new CodeInstruction(OpCodes.Call, proceed),
                new CodeInstruction(OpCodes.Brtrue, continueQuote), new CodeInstruction(OpCodes.Ret)
            });
            code.InsertRange(0, new[] {
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(SupplierVisit), nameof(SupplierVisit.Capture))),
                new CodeInstruction(OpCodes.Stloc, origin)
            });
            return code;
        }

        [HarmonyPriority(Priority.Last)]
        private static void Prefix(bool __runOriginal, out ProductionSupplyRuntime.PurchaseCall? __state)
        {
            var owner = NativeGameAccess.ExistingStore;
            __state = __runOriginal && owner != null ? WorkroomDriver.Current?.ProductionSupplies.BeginPurchase(owner, true) : null;
        }
        private static void Postfix(bool __runOriginal, ProductionSupplyRuntime.PurchaseCall? __state)
        { if (__state != null) __state.Returned = __runOriginal; }
        private static Exception? Finalizer(Exception? __exception, ProductionSupplyRuntime.PurchaseCall? __state) => Finish(__state, __exception);
    }
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.GetWholesalePrice), new Type[] { })]
    internal static class WholesaleQuote
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(PlayerStore __instance, int __result) =>
            WorkroomDriver.Current?.ProductionSupplies.ObserveWholesaleQuote(__instance, __result);
    }
    private static Exception? Finish(ProductionSupplyRuntime.PurchaseCall? call, Exception? failure)
    {
        if (call != null)
            try { call.Runtime.FinishPurchase(call); }
            catch (Exception error) { call.Runtime.PurchaseFailed(error); }
        return failure;
    }
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.OnItemBought), new[] { typeof(GameItem), typeof(int) })]
    internal static class Bought
    {
        private static void Postfix(PlayerStore __instance, GameItem gameItem, int __1, bool __runOriginal)
        { if (__runOriginal) WorkroomDriver.Current?.ProductionSupplies.ObservePurchase(__instance, gameItem, __1); }
    }
}
