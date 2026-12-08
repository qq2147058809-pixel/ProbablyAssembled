using HarmonyLib;

namespace PCExpansion;

// Both the native ghost colour and the release decision use IsFormationValid.
[HarmonyPatch(typeof(ItemMultiSelectHandler), "IsFormationValid", new[] { typeof(GameInventory), typeof(int), typeof(int) })]
internal static class GalleryGroupPlacementPreview
{
    private static void Postfix(ItemMultiSelectHandler __instance, GameInventory __0, ref bool __result)
    {
        if (__result) __result = CollectionProtectionHooks.CanPlaceTrashGroup(__0, __instance.Native().selectedItems);
    }
}
