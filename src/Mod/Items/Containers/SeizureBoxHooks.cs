using System;
using HarmonyLib;

namespace PCExpansion;

/// <summary>Original seizure-box visibility, quote hiding and native ownership boundaries.</summary>
internal static class SeizureBoxHooks
{
    // Better Item Tooltips builds both its preview fingerprint and its list inside the basic tooltip finalizer.
    [HarmonyPatch(typeof(GameItemElement), "GetTooltipBasic", new Type[0])]
    internal static class SealedPreviewScope
    {
        [ThreadStatic] internal static GameItem? Current;

        [HarmonyPriority(Priority.First)]
        private static void Prefix(GameItemElement __instance, out (bool Entered, GameItem? Previous) __state)
        {
            __state = default;
            if (!SeizureBoxItemDetails.SkinLoaded) return;
            __state = (true, Current);
            Current = SeizureBoxItemDetails.IsSealedBox(__instance) ? __instance : null;
        }

        [HarmonyAfter("mod.amres.sectioned_tooltips")]
        [HarmonyPriority(Priority.Last)]
        private static void Finalizer((bool Entered, GameItem? Previous) __state)
        {
            if (__state.Entered) Current = __state.Previous;
        }
    }

    [HarmonyPatch(typeof(LockHelper), nameof(LockHelper.IsCurrentlyLocked), new[] { typeof(GameItem) })]
    internal static class PreviewLockPatch
    {
        private static void Postfix(GameItem item, ref bool __result)
        {
            var preview = SealedPreviewScope.Current;
            if (preview != null && ReferenceEquals(item, preview)) __result = true;
        }
    }

    [HarmonyPatch(typeof(ItemMouseDoubleClickHandler), nameof(ItemMouseDoubleClickHandler.OpenContentAction), new[] { typeof(GameItem), typeof(UnityEngine.Vector2) })]
    internal static class OpenGuardPatch
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(GameItem newItem, out bool __state)
        {
            __state = false;
            if (!SeizureBoxes.IsBox(newItem)) return true;
            if (!GeneralHelper.IsItemOwned(newItem))
            {
                CaseUnboxing.Notify(LanguageText.Get("security.box.not_owned"));
                return false;
            }
            if (!newItem.IsTag(SeizureBoxes.FilledTag)) return false;
            __state = newItem.IsTag(SeizureBoxes.SealedTag);
            return true;
        }

        private static void Postfix(GameItem newItem, bool __state)
        {
            if (!__state || !SeizureBoxes.IsBox(newItem)) return;
            var window = newItem.contentWindow?.handler;
            if (window?.gameObject?.activeSelf != true) return;
            newItem.DisableTag(SeizureBoxes.SealedTag, false);
            newItem.SetValue(0);
        }
    }

    [HarmonyPatch(typeof(GameItem), nameof(GameItem.GetCurrentChildValue), new[] { typeof(System.Boolean), typeof(System.Boolean), typeof(System.Boolean), typeof(System.Boolean) })]
    internal static class HiddenValuePatch
    {
        private static bool Prefix(GameItem __instance, ref int __result)
        {
            if (!SeizureBoxes.IsBox(__instance) || !__instance.IsTag(SeizureBoxes.SealedTag)) return true;
            __result = 0;
            return false;
        }
    }

    [HarmonyPatch(typeof(ContainerHelper), nameof(ContainerHelper.CreateContainerTooltip), new[] { typeof(RichTextBuilder), typeof(GameItem) })]
    internal static class HiddenTooltipPatch
    {
        private static bool Prefix(GameItem item) => !SeizureBoxes.IsBox(item) || !item.IsTag(SeizureBoxes.SealedTag);
    }

    [HarmonyPatch(typeof(GeneralHelper), nameof(GeneralHelper.SetItemOwned), new[] { typeof(GameItem), typeof(System.Boolean) })]
    internal static class ContentOwnershipPatch
    {
        private static void Postfix(GameItem item, bool own)
        {
            if (!SeizureBoxes.IsBox(item)) return;
            SeizureOwnership.Synchronize(item, own);
        }
    }

}
