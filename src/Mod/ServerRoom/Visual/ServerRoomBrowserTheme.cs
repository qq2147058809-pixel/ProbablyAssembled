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
    private static Mode mode = Mode.Soft;
    internal static Mode Current => mode;
    internal static string Name => LanguageText.Get("serverroom.web.theme_" + mode.ToString().ToLowerInvariant());

    internal static void Initialize(IModPreferenceGroup category)
    {
        preferences = category;
        setting = category.CreateEntry("BrowserTheme", (int)Mode.Soft,
            LanguageText.Get("serverroom.web.theme_preference"), LanguageText.Get("serverroom.web.theme_description"));
        mode = setting.Value is >= 0 and <= 2 ? (Mode)setting.Value : Mode.Soft;
    }

    internal static void RefreshLabels()
    {
        if (setting == null) return;
        setting.DisplayName = LanguageText.Get("serverroom.web.theme_preference");
        setting.Description = LanguageText.Get("serverroom.web.theme_description");
    }

    internal static void Cycle()
    {
        mode = ServerRoomBrowserPalette.Next(mode);
        if (setting == null) return;
        setting.Value = (int)mode;
        try { preferences?.Save(); }
        catch (Exception ex) { Core.Log?.Warning("BrowserTheme: " + ex.Message); }
    }

    internal static Color ColorFor(Tone tone)
    {
        var value = ServerRoomBrowserPalette.ColorFor(mode, tone);
        return new Color(value.R, value.G, value.B, value.A);
    }

    internal static Color Selection
    {
        get
        {
            var value = ServerRoomBrowserPalette.Selection(mode);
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
