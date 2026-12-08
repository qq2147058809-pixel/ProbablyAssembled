// Copyright © 2026 阿铭。复用须先取得作者书面许可，详见项目根目录COPYRIGHT.md。
using System;
using HarmonyLib;
using UnityEngine;

namespace PCExpansion
{
    [HarmonyPatch(typeof(CommonTooltipHelper), nameof(CommonTooltipHelper.CreateItemTypeTooltip))]
    internal static class CollectionTypeTooltipPatch
    {
        private static void Prefix(RichTextBuilder __0, GameItem __1)
        {
            if (NativeSaveHooks.Active?.Enabled != true ||
                CollectionCatalog.Find(Core.Clean(__1.identifier)) == null) return;
            // A display category only; the saved type list and custody tags stay untouched.
            __0.Add(" [" + LanguageText.Get("item.category.collection") + "]", RenderHandler.ColorPalette.LightCyan);
        }
    }

    [HarmonyPatch(typeof(TypeHelper), nameof(TypeHelper.GetTypeDisplayName))]
    internal static class FormalTypeNamePatch
    {
        private static bool Prefix(string __0, ref string __result)
        {
            if (!(NativeSaveHooks.Active?.Enabled == true)) return true;
            var key = __0 == ComponentNative.SuppliesType ? "item.category.computer_supplies" :
                __0 == "PCREPAIR_HIGH_END_PARTS" ? "item.category.high_end_parts" : null;
            if (key == null) return true;
            __result = LanguageText.Get(key); return false;
        }
    }
    [HarmonyPatch(typeof(TypeHelper), nameof(TypeHelper.GetTypeColor))]
    internal static class FormalTypeColorPatch
    {
        private static bool Prefix(string __0, ref Color __result)
        {
            if (!(NativeSaveHooks.Active?.Enabled == true) || (__0 != ComponentNative.SuppliesType && __0 != "PCREPAIR_HIGH_END_PARTS")) return true;
            __result = TypeHelper.GetTypeColor(__0 == "PCREPAIR_HIGH_END_PARTS" ? "LUXURY_ITEM" : "MATERIAL"); return false;
        }
    }
}

namespace PCExpansion.FormalR02
{
    [HarmonyPatch(typeof(GameItem), nameof(GameItem.MayStack), new[] { typeof(GameItem) })]
    internal static class FormalPartStackPatch
    {
        private static bool Prefix(GameItem __instance, GameItem otherItem, ref bool __result)
        {
            if (!(NativeSaveHooks.Active?.Enabled == true) || !(Core.Clean(__instance.identifier).StartsWith("pcrepair.", StringComparison.Ordinal) ||
                Core.Clean(otherItem?.identifier).StartsWith("pcrepair.", StringComparison.Ordinal))) return true;
            __result = false; return false;
        }
    }
    [HarmonyPatch(typeof(GameItem), nameof(GameItem.GetStackSlot), new[] { typeof(GameItem) })]
    internal static class FormalPartStackSlotPatch
    {
        private static bool Prefix(GameItem __instance, GameItem itemToBeStacked, ref SlotMarker __result)
        {
            if (!(NativeSaveHooks.Active?.Enabled == true) || !(Core.Clean(__instance.identifier).StartsWith("pcrepair.", StringComparison.Ordinal) ||
                Core.Clean(itemToBeStacked?.identifier).StartsWith("pcrepair.", StringComparison.Ordinal))) return true;
            __result = null!; return false;
        }
    }
    [HarmonyPatch(typeof(GameItemElement), nameof(GameItemElement.ResolveSpriteByName))]
    internal static class FormalItemSprite
    {
        private static bool Prefix(string name, ref Sprite __result)
        {
            if (NativeSaveHooks.Active?.Enabled != true || !ItemSprites.IsSpriteKey(name)) return true;
            var current = ItemSprites.Get(name);
            if (current == null) return true;
            __result = current;
            return false;
        }
    }
}

namespace PCExpansion
{
    [HarmonyLib.HarmonyPatch(typeof(GameItemElement), "ResolveItemSprite")]
    internal static class FormalCollectionItemSpritePatch
    {
        private static void Postfix(GameItemElement __instance, ref Sprite __result)
        {
            var identifier = Core.Clean(__instance.identifier);
            if (NativeSaveHooks.Active?.Enabled != true) return;
            if (GalleryCatalog.IsItem(identifier))
            {
                // A gallery footprint is a filled rectangle, including transparent sprite pixels.
                if (__instance.background?.image != null) __instance.background.image.alphaHitTestMinimumThreshold = 0f;
                return;
            }
            if (CollectionCatalog.Find(identifier) == null) return;
            var sprite = ItemSprites.Get(identifier);
            if (sprite == null) return;
            // Saved template paths are not collection identity. Restore the adopted
            // art without changing payload fields, and hit every occupied cell.
            __result = sprite;
            if (__instance.background?.image != null)
                __instance.background.image.alphaHitTestMinimumThreshold = 0f;
            if (__instance.inner?.image != null) __instance.inner.image.sprite = sprite;
            if (__instance.fakeInner?.image != null) __instance.fakeInner.image.sprite = sprite;
        }
    }
}
