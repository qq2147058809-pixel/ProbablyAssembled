using System;
using HarmonyLib;
using PCExpansion.Logic.StartingPerks;

namespace PCExpansion;

internal static class StartingPerkHooks
{
    private static string? ShortName(string? id)
    {
        foreach (var definition in StartingPerkRules.Definitions)
            if (id == definition.Id) return definition.Name;
        return null;
    }
    private static void EnsureIcons()
    {
        var icons = StartingPerkIconLoader.perkIcons;
        if (icons == null) return;
        foreach (var definition in StartingPerkRules.Definitions)
        {
            var name = definition.Name;
            var sprite = ItemSprites.Get("perk_" + name);
            if (sprite != null) icons[definition.Id] = sprite;
        }
    }

    [HarmonyPatch(typeof(StartingPerkIconLoader), "Start", new Type[] { })]
    internal static class IconLoaderPatch
    {
        [HarmonyPriority(Priority.Last)]
        internal static void Postfix() => EnsureIcons();
    }
    [HarmonyPatch(typeof(StartingPerkElement), "Start", new Type[] { })]
    internal static class ElementPatch
    {
        internal static void Prefix(StartingPerkElement __instance)
        { if (ShortName(__instance.perk?.id ?? __instance.id) != null) EnsureIcons(); }
    }
    [HarmonyPatch(typeof(StartingPerkElement), nameof(StartingPerkElement.SetTooltipContent), new Type[] { typeof(StartingPerk) })]
    internal static class TooltipPatch
    {
        internal static void Prefix(StartingPerk __0)
        {
            var name = __0 == null ? null : ShortName(__0.id);
            if (name == null || !LanguageText.IsChinese) return;
            var ui = PerkUIController.Instance;
            if (ui == null) return;
            var font = FontLoader.Instance?.simplifiedChineseFont ?? throw new InvalidOperationException("开局特性简体字体尚未就绪。");
            var text = LanguageText.Get("starting_perk." + name + ".name") + LanguageText.Get("starting_perk." + name + ".description");
            var missing = false;
            foreach (var character in text)
                if (!char.IsWhiteSpace(character) && !font.HasCharacter(character, false, false)) { missing = true; break; }
            if (missing) font.TryAddCharacters(text, out string _, true);
            foreach (var character in text)
                if (!char.IsWhiteSpace(character) && !font.HasCharacter(character, false, false))
                    throw new InvalidOperationException("开局特性简体字体缺字：U+" + ((int)character).ToString("X4"));
            if (ui.startingPerkTooltipTitle != null) ui.startingPerkTooltipTitle.font = font;
            if (ui.startingPerkTooltipDescription != null) ui.startingPerkTooltipDescription.font = font;
        }
    }

    [HarmonyPatch(typeof(StartingPerkContent), nameof(StartingPerkContent.HandleNewGamePerk), new Type[] { })]
    internal static class NewGamePatch
    {
        [HarmonyPriority(Priority.Last)]
        internal static void Postfix()
        {
            var driver = WorkroomDriver.Current;
            var token = driver?.SaveSession.SessionToken;
            try { driver?.StartingGifts.HandleNewGame(); }
            catch (Exception error)
            {
                if (driver == null || !ReferenceEquals(token, driver.SaveSession.SessionToken)) return;
                driver.StartingGifts.SessionLeaving();
                driver?.SaveSession.Failed("开局赠品交付", error);
            }
        }
    }
}
