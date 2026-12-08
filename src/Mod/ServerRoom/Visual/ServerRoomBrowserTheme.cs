using System;
using UnityEngine;
using UnityEngine.UI;
using Mode = PCExpansion.ServerRoomBrowserPalette.Mode;
using Tone = PCExpansion.ServerRoomBrowserPalette.Tone;

namespace PCExpansion;

/// <summary>Local browser appearance only; never part of a player's save document.</summary>
internal static class ServerRoomBrowserTheme
{
    private static IModPreferenceGroup? preferences;
    private static IModPreference<int>? setting;
    internal static event Action? Changed;
    internal static Mode Current => setting?.Value is int value && value is >= 0 and <= 2 ? (Mode)value : Mode.Soft;
    internal static string Name => LanguageText.Get("serverroom.web.theme_" + Current.ToString().ToLowerInvariant());

    internal static void Initialize(IModPreferenceGroup category)
    {
        if (setting != null) setting.Changed -= OnSettingChanged;
        preferences = category;
        setting = category.CreateEntry("BrowserTheme", (int)Mode.Soft,
            LanguageText.Get("serverroom.web.theme_preference"), LanguageText.Get("serverroom.web.theme_description"));
        setting.Changed += OnSettingChanged;
    }

    private static void OnSettingChanged(int value) => Changed?.Invoke();

    internal static void RefreshLabels()
    {
        if (setting == null) return;
        setting.DisplayName = LanguageText.Get("serverroom.web.theme_preference");
        setting.Description = LanguageText.Get("serverroom.web.theme_description");
    }

    internal static void Cycle()
    {
        if (setting == null) return;
        setting.Value = (int)ServerRoomBrowserPalette.Next(Current);
        try { preferences?.Save(); }
        catch (Exception ex)
        {
            Core.Log?.Warning("BrowserTheme: " + ex.Message);
            OperationNotices.Feedback(() => OperationNotices.Show(LanguageText.Get("preferences.save_failed")));
        }
    }

    internal static Color ColorFor(Tone tone)
    {
        var value = ServerRoomBrowserPalette.ColorFor(Current, tone);
        return new Color(value.R, value.G, value.B, value.A);
    }

    internal static Color Selection
    {
        get
        {
            var value = ServerRoomBrowserPalette.Selection(Current);
            return new Color(value.R, value.G, value.B, value.A);
        }
    }

    internal static ColorBlock Controls => new() {
        normalColor = Color.white,
        highlightedColor = Current == Mode.Dark ? new Color(1.08f, 1.08f, 1.08f, 1) : new Color(.96f, .96f, .96f, 1),
        pressedColor = new Color(.90f, .90f, .90f, 1), selectedColor = Color.white,
        disabledColor = new Color(.86f, .86f, .86f, 1), colorMultiplier = 1, fadeDuration = .06f
    };
}
