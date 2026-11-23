using UnityEngine.Localization;
using UnityEngine.Localization.Settings;

namespace PCExpansion;

// The game compares live localized water names with static strings. Refresh the
// six fields AND the existing array: the water dialog also reads that array.
internal static class WaterDisplayLocaleSync
{
    internal static void Attach()
    {
        LanguageText.LanguageChanged += Refresh;
        LocalizationSettings.SelectedLocaleChanged += LocaleChanged;
        ModHook.OnGameLoadedLate += Refresh;
    }

    internal static void Detach()
    {
        LanguageText.LanguageChanged -= Refresh;
        LocalizationSettings.SelectedLocaleChanged -= LocaleChanged;
        ModHook.OnGameLoadedLate -= Refresh;
    }

    private static void LocaleChanged(Locale locale)
    {
        // Before our assets are ready, the ready event will perform the refresh.
        if (LanguageText.Ready) Refresh();
    }

    internal static void Refresh()
    {
        var names = new string[6];
        for (var i = 0; i < names.Length; i++)
            names[i] = WaterFeatureHelper.WATER_DISPLAY_LOCALIZED[i];

        WaterFeatureHelper.PURE_WATER_DISPLAY = names[0];
        WaterFeatureHelper.HIGH_QUALITY_WATER_DISPLAY = names[1];
        WaterFeatureHelper.BASE_WATER_DISPLAY = names[2];
        WaterFeatureHelper.GHOSTWATER_DISPLAY = names[3];
        WaterFeatureHelper.RUST_WATER_DISPLAY = names[4];
        WaterFeatureHelper.GUTTERFLOW_WATER_DISPLAY = names[5];
        for (var i = 0; i < names.Length; i++)
            WaterFeatureHelper.WATER_DISPLAY[i] = names[i];
    }
}
