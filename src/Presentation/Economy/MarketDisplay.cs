using System;
using System.Collections.Generic;

namespace PCExpansion;

internal static class MarketDisplay
{
    internal readonly struct Label
    {
        internal readonly string NameKey;
        internal readonly bool Assembled, Gpu, Ram;
        internal Label(string nameKey, bool assembled, bool gpu, bool ram)
        { NameKey = nameKey; Assembled = assembled; Gpu = gpu; Ram = ram; }
    }
    internal static Label[] Labels(bool ai, bool crypto, bool gpu, bool ram, bool assembled)
    {
        var labels = new List<Label>(2);
        if (crypto && gpu) labels.Add(new Label("event.crypto.name", assembled, true, false));
        if (ai && (ram || gpu && !crypto)) labels.Add(new Label("event.ai.name", assembled, gpu && !crypto, ram));
        return labels.ToArray();
    }
    // Continuation cells intentionally have no event name.
    internal static string CalendarName(string rendered, string saved, string translated) =>
        rendered == saved ? translated : rendered;

    // Native news adds a prefix and duration around the saved-language span.
    // An ambiguous match cannot be safely projected into the current language.
    internal static string? NewsDescription(string? rendered, string saved, string translated)
    {
        if (string.IsNullOrEmpty(saved) || rendered == null) return rendered;
        var at = rendered.IndexOf(saved, StringComparison.Ordinal);
        return at >= 0 && rendered.IndexOf(saved, at + saved.Length, StringComparison.Ordinal) < 0
            ? rendered.Substring(0, at) + translated + rendered.Substring(at + saved.Length) : rendered;
    }
}
