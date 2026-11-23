using System;
using HarmonyLib;

namespace PCExpansion;

// The native reader retains its activation callbacks, navigation and audio.
internal static class ComputerManualHooks
{
    [HarmonyPatch(typeof(GameItem), nameof(GameItem.ActivateSlotItem), new Type[] { })]
    internal static class ActivatePatch
    {
        private static bool Prefix(GameItem __instance)
        {
            if (!HandbookIds.IsNew(__instance.identifier)) return true;
            try
            {
                if (!__instance.MayActivateSlotItem() || !__instance.CanActivateSlotItem()) return false;
                if (WorkroomDriver.Current?.Manual.Open(__instance.identifier) == true) return true;
            }
            catch (Exception ex)
            {
                Core.Log?.Error("电脑装机交易手册互动失败：" + ex);
            }
            OperationNotices.Feedback(() => OperationNotices.Show(LanguageText.Get("handbook.open_failed")));
            return false;
        }
    }

    [HarmonyPatch(typeof(MultiPageUIManager), "ShowPage", new[] { typeof(int) })]
    internal static class PagePatch
    {
        private static void Postfix(MultiPageUIManager __instance) =>
            WorkroomDriver.Current?.Manual.PageShown(__instance);
    }
}
