using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace PCExpansion;

// String presentation only; native tooltip generation and snapshot reads stay with the caller.
internal static class ItemInformationPresentation
{
    private static readonly Regex componentName = new(@"^(?<kind>[^·\r\n]+)·(?<model>[^\r\n]+) T(?<tier>[1-5])(?<tail>(?:（破损）)?(?:（已装配）)?(?: .*)?)$", RegexOptions.CultureInvariant);
    internal static string NormalizeComponentName(string name)
    {
        if (string.IsNullOrEmpty(name)) return name;
        var match = componentName.Match(name);
        if (!match.Success) return name;
        var kind = match.Groups["kind"].Value;
        if (kind.Length >= 3 && kind[^3] == ' ' && kind[^2] == 'T' && kind[^1] is >= '1' and <= '5') return name;
        return kind + " T" + match.Groups["tier"].Value + "·" + match.Groups["model"].Value + match.Groups["tail"].Value;
    }

    internal sealed class Content
    {
        internal string Basic = "", Advanced = "", Characters = "";
    }

    internal sealed class Facts
    {
        internal string Name = "", ValueText = "", QuantityText = "", BrokenText = "", TypeMarkup = "";
        internal string ShortDescription = "", LongDescription = "", Flavor = "";
        internal int Count;
        internal bool Broken;
    }

    internal static Content FromNative(string? nakedText, string? richForeground)
    {
        if (string.IsNullOrWhiteSpace(nakedText))
            throw new InvalidOperationException("原版物品提示内容为空。");
        var formatted = string.IsNullOrWhiteSpace(richForeground) ? Escape(nakedText!) : richForeground!;
        // Native absolute pixel sizes must not override the workroom font and scale.
        var text = Regex.Replace(formatted, @"</?size(?:=[^>]+)?>", "", RegexOptions.IgnoreCase);
        return new Content { Basic = text, Advanced = text, Characters = nakedText! };
    }

    internal static Content FromFacts(Facts facts)
    {
        var lines = new List<string>
        {
            "<b><color=#C4C4B0>" + Escape(facts.Name) + "</color></b>",
            "<color=#429D8A>" + Escape(facts.ValueText) + "</color>"
        };
        if (facts.Count > 1) lines.Add(Escape(facts.QuantityText));
        if (facts.TypeMarkup.Length != 0) lines.Add(facts.TypeMarkup);
        if (facts.Broken) lines.Add("<color=#E49B7C>" + Escape(facts.BrokenText) + "</color>");

        var basic = new List<string>(lines);
        if (!string.IsNullOrWhiteSpace(facts.ShortDescription)) basic.Add(Escape(facts.ShortDescription));
        if (!string.IsNullOrWhiteSpace(facts.Flavor)) basic.Add("<i>" + Escape(facts.Flavor) + "</i>");
        var detailed = new List<string>(lines);
        var description = string.IsNullOrWhiteSpace(facts.LongDescription) ? facts.ShortDescription : facts.LongDescription;
        if (!string.IsNullOrWhiteSpace(description)) detailed.Add(Escape(description));
        if (!string.IsNullOrWhiteSpace(facts.Flavor)) detailed.Add("<i>" + Escape(facts.Flavor) + "</i>");
        return new Content
        {
            Basic = string.Join("\n", basic),
            Advanced = string.Join("\n", detailed),
            Characters = facts.Name + facts.ShortDescription + facts.LongDescription + facts.Flavor + string.Join("", lines)
        };
    }

    internal static string Escape(string text) => text.Replace("<", "&lt;").Replace(">", "&gt;");
}
