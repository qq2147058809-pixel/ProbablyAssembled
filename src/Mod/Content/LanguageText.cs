using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace PCExpansion;

/// <summary>Official localization access; authoring IDs and external story IDs stay stable.</summary>
public static class LanguageText
{
    private static readonly Dictionary<string, string> Keys = ReadMap("keys");
    private static readonly HashSet<string> Reported = new(StringComparer.Ordinal);
    private static string localeCode = "zh";
    internal static event Action? LanguageChanged;
    public static event Action? OwnerStateChanged;
    public static bool OwnerEnabled { get; private set; }
    internal static bool Ready { get; private set; }
    internal static bool IsChinese => localeCode == "zh";
    internal static string LocaleCode => localeCode;

    private static Dictionary<string, string> ReadMap(string name)
    {
        using var stream = typeof(LanguageText).Assembly.GetManifestResourceStream("PCExpansion.Localization." + name + ".json")
            ?? throw new InvalidOperationException("Missing localization metadata: " + name);
        using var reader = new StreamReader(stream, new System.Text.UTF8Encoding(false, true));
        return ContentJson.StringMap(ContentJson.ParseObject(reader.ReadToEnd()));
    }

    internal static void SetOwnerEnabled(bool value)
    {
        if (OwnerEnabled == value) return;
        OwnerEnabled = value;
        if (value)
        {
            ModHook.OnModAssetsLoaded += AssetsLoaded;
            // Re-enabling an owner may reuse resources already loaded by the official loader.
            var owner = ModLoader.Mods.Find(mod => mod.Manifest.ID == "pcexpansion");
            if (owner != null && owner.Localization.Count != 0) AssetsLoaded(owner);
        }
        else
        {
            ModHook.OnModAssetsLoaded -= AssetsLoaded;
            Ready = false;
        }
        OwnerStateChanged?.Invoke();
    }

    private static void AssetsLoaded(LoadedMod owner)
    {
        if (!OwnerEnabled || owner.Manifest.ID != "pcexpansion") return;
        var locale = ModHelper.GetCurrentLocale();
        localeCode = locale == null ? "en" : locale.Identifier.Code;
        Ready = true;
        LanguageChanged?.Invoke();
    }

    internal static bool HasKey(string id) => Keys.ContainsKey(id);

    internal static string Get(string id, params object[] arguments)
    {
        if (!Keys.TryGetValue(id, out var key))
        {
            WarnOnce(id, "Unknown localization ID: " + id);
            return id;
        }
        // Init/OnEnable may prepare deferred preference labels. The owner
        // refreshes those labels after its own OnModAssetsLoaded notification.
        if (!Ready) return key;
        var template = ModHelper.GetLocalized("pcexpansion", key);
        if (template == key) return key;
        var values = new object[arguments.Length];
        for (var i = 0; i < values.Length; i++)
            values[i] = arguments[i] is TextArgument text
                ? Get(text.Key)
                : arguments[i];
        try { return string.Format(CultureInfo.InvariantCulture, template, values); }
        catch (FormatException)
        {
            // CSV is externally editable; a malformed installed value must be
            // visible as a failed lookup, never a Chinese fallback or blank UI.
            WarnOnce(id + ":format", "Invalid localized format: " + id);
            return key;
        }
    }

    internal static object Argument(string key) => new TextArgument(key);

    private static void WarnOnce(string key, string message)
    {
        if (Reported.Add(key)) Core.Log?.Warning(message);
    }

    private sealed class TextArgument
    {
        internal readonly string Key;
        internal TextArgument(string key) => Key = key;
    }
}
