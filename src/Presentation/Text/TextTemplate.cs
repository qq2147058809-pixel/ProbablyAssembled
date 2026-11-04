using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace PCExpansion;

// Validates composite formatting before extracting the template's argument contract.
internal static class TextTemplate
{
    internal static HashSet<string> Arguments(string value)
    {
        var arguments = new object[16]; Array.Fill(arguments, "0");
        _ = string.Format(CultureInfo.InvariantCulture, value, arguments);
        return Regex.Matches(value, @"(?<!\{)\{(\d+)(?:[,}:])").Cast<Match>()
            .Select(match => match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
    }
}
