using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace PCExpansion;

// Native destructive entry points share collection policy and exact candidate exemptions.
internal static class CollectionProtectionHooks
{
    private static bool Protected(GameItem? root) =>
        NativeSaveHooks.Active?.Enabled == true && root != null && CollectionProtection.ProtectedNative(root);

    private static bool HasReservedContents(GameItem? root) =>
        NativeSaveHooks.Active?.Enabled == true && root != null && CollectionProtection.ProtectedDisposition(root);

    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.SellItem), new[] { typeof(GameItem) })]
    private static class SaleCommit
    { [HarmonyPriority(Priority.First)] private static bool Prefix(GameItem __0) => !HasReservedContents(__0); }
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.CanSellThisItem), new[] { typeof(GameItem), typeof(bool) })]
    private static class SaleEligibility
    { private static bool Prefix(GameItem __0, ref bool __result) { if (!HasReservedContents(__0)) return true; __result = false; return false; } }
    [HarmonyPatch(typeof(StoreRequest), nameof(StoreRequest.CanThisItemFillRequest), new[] { typeof(GameItem) })]
    private static class RequestCommit
    { private static bool Prefix(GameItem __0, ref bool __result) { if (!HasReservedContents(__0)) return true; __result = false; return false; } }
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.AcceptBarter))]
    private static class BarterCommit
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix()
        {
            if (!(NativeSaveHooks.Active?.Enabled == true)) return true;
            var entry = EmporiumEntry.Instance;
            return entry != null && !Any(entry.frontInvinvElement) && !Any(entry.backInvinvElement);
        }
        private static bool Any(GameInventory inventory) => inventory != null && inventory.childItems.Any(item => GeneralHelper.IsItemOwned(item) && HasReservedContents(item));
    }
    [HarmonyPatch]
    private static class NativeRepairEligibility
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(GameItem), nameof(GameItem.MayTarget), new[] { typeof(GameItem) });
            yield return AccessTools.DeclaredMethod(typeof(GameItem), nameof(GameItem.CanTarget), new[] { typeof(GameItem) });
        }
        // Native rejection needs no custody traversal. Actual Target/Behaviour
        // commits below still recheck before an item can be consumed.
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(GameItem __instance, GameItem __0, ref bool __result)
        { if (__result && (Protected(__instance) || Protected(__0))) __result = false; }
    }
    [HarmonyPatch(typeof(GameItem), nameof(GameItem.Target), new[] { typeof(GameItem) })]
    private static class NativeTargetCommit
    { [HarmonyPriority(Priority.First)] private static bool Prefix(GameItem __instance, GameItem __0) => !Protected(__instance) && !Protected(__0); }
    [HarmonyPatch(typeof(ItemBehaviourManager), nameof(ItemBehaviourManager.Target), new[] { typeof(GameItem), typeof(GameItem) })]
    private static class NativeBehaviourCommit
    { [HarmonyPriority(Priority.First)] private static bool Prefix(GameItem __0, GameItem __1) => !Protected(__0) && !Protected(__1); }
    [HarmonyPatch(typeof(GraphUtils), nameof(GraphUtils.TryDestroyAll), new[] { typeof(List<GameItem>), typeof(int) })]
    private static class MaterialCommit
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(List<GameItem> __0, int __1, ref int __result)
        {
            if (!(NativeSaveHooks.Active?.Enabled == true) || __0 == null) return true;
            var remaining = __1;
            // GraphUtils.TryDestroyAll visits the original list in order. A zero
            // stack is still visited/destroyed; the positive request stops only
            // after subtracting that stack. Never inspect an unvisited tail or
            // select a different, unprotected material in its place.
            foreach (var item in __0)
            {
                var destroy = item != null && (__1 <= 0 || Math.Min(remaining, item.unitCount) == item.unitCount);
                if (item == null || Protected(item) || !CollectionMaterialCallbacks.MutationAllowed(item, destroy, !destroy))
                {
                    // The native return value is the unconsumed request. For
                    // all-mode there is no positive request, so use a nonzero
                    // refusal sentinel without summing possibly invalid stacks.
                    __result = __1 > 0 ? __1 : 1;
                    return false;
                }
                if (__1 <= 0) continue; // Native all-mode destroys every entry.
                remaining = unchecked(remaining - Math.Min(remaining, item.unitCount));
                if (remaining <= 0) break;
            }
            // Foreign delegates are rejected across the visited plan before
            // the first write. Preserved native callbacks still lack a general
            // rollback API; this does not certify arbitrary patched factories.
            return true;
        }
    }
    private static bool Trash(GameInventory? inventory)
    {
        if (!(NativeSaveHooks.Active?.Enabled == true) || inventory == null) return false;
        var entry = EmporiumEntry.Instance;
        return entry != null && (ReferenceEquals(inventory, entry.trashcanInvElement) || ReferenceEquals(inventory, entry.trashInvElement));
    }
    [HarmonyPatch]
    private static class TrashAdmission
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(GameGridInventory), nameof(GameGridInventory.UncheckedAccept), new[] { typeof(GameItem) });
            yield return AccessTools.DeclaredMethod(typeof(GameSlotInventory), nameof(GameSlotInventory.UncheckedAccept), new[] { typeof(GameItem) });
        }
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(GameInventory __instance, GameItem __0, ref bool __result)
        { if (!Trash(__instance) || !HasReservedContents(__0)) return true; __result = false; return false; }
    }
    [HarmonyPatch(typeof(SlotMarker), nameof(SlotMarker.TryAcceptOnce), new[] { typeof(int) })]
    private static class TrashTransfer
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(SlotMarker __instance, ref int __result)
        { if (!Trash(__instance.inventory) || !HasReservedContents(__instance.item)) return true; __result = 0; return false; }
    }
    [HarmonyPatch(typeof(GameItemElement), nameof(GameItemElement.Destroy), new Type[] { })]
    private static class DestroyCommit
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(GameItemElement __instance) => NativeItemCodec.CandidateDestroyAllowed(__instance) ||
            CollectionProtection.CandidateDestroyAllowed(__instance) ||
            !Protected(__instance);
    }
}
