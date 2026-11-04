using System;
using HarmonyLib;

namespace PCExpansion;

internal static class ComputerManual
{
    internal const string Id = "pcrepair.computer_build_guide";
    internal const string SpriteKey = "pcrepair.computer_build_guide_sprite";
}

// The native reader retains its activation callbacks, navigation and audio.
internal static class ComputerManualHooks
{
    [HarmonyPatch(typeof(GameItem), nameof(GameItem.ActivateSlotItem), new Type[] { })]
    internal static class ActivatePatch
    {
        private static bool Prefix(GameItem __instance)
        {
            if (__instance.identifier != ComputerManual.Id) return true;
            try
            {
                if (!__instance.MayActivateSlotItem() || !__instance.CanActivateSlotItem()) return false;
                WorkroomDriver.Current?.Manual.Open();
                return true;
            }
            catch (Exception ex)
            {
                Core.Log?.Error("电脑装机交易手册互动失败：" + ex);
                return false;
            }
        }
    }

    [HarmonyPatch(typeof(MultiPageUIManager), "ShowPage", new[] { typeof(int) })]
    internal static class PagePatch
    {
        private static void Postfix(MultiPageUIManager __instance) =>
            WorkroomDriver.Current?.Manual.PageShown(__instance);
    }
}
