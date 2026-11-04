using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion.Presentation.Workroom;

internal sealed class ComponentAssemblyText
{
    internal readonly string ObjectName, Header, Summary, Capacity, Refusal;
    internal readonly IReadOnlyList<string> Rows;
    internal readonly RepairLabels Labels;
    internal readonly bool Allowed, Split;
    internal ComponentAssemblyText(string name, string header, string summary, string capacity, string refusal,
        IEnumerable<string> rows, RepairLabels labels, bool allowed, bool split)
    { ObjectName = name; Header = header; Summary = summary; Capacity = capacity; Refusal = refusal;
        Rows = Array.AsReadOnly(rows.ToArray()); Labels = labels; Allowed = allowed; Split = split; }
}
internal sealed class ComponentAssemblyDisplay
{
    internal readonly string Summary, SplitText, RichText, Status;
    internal ComponentAssemblyDisplay(string summary, string split, string richText, string status)
    { Summary = summary; SplitText = split; RichText = richText; Status = status; }
}
internal static class ComponentAssemblyPresentation
{
    internal static ComponentAssemblyDisplay Build(ComponentAssemblyText input)
    {
        var split = string.Join("\n", new[] { input.Header }.Where(value => value.Length != 0).Concat(input.Rows));
        var summary = input.Summary + (input.Capacity.Length == 0 ? "" : "\n" + input.Capacity);
        if (!input.Split)
            summary = "<color=#E0C778><b>" + Escape(input.Header) + "</b></color>\n" + Escape(summary);
        var display = MachineRepairPresentation.Build(new MachineRepairInput(input.ObjectName, "", input.Refusal,
            split, input.Allowed, Array.Empty<RepairMaterialLine>(), input.Labels));
        return new ComponentAssemblyDisplay(summary, split, display.RichText, input.Allowed ? "" : input.Refusal);
    }
    private static string Escape(string text)
    {
        var result = new System.Text.StringBuilder();
        foreach (var character in text)
            result.Append(character == '<' ? "<noparse><</noparse>" : character == '>' ? "<noparse>></noparse>" : character.ToString());
        return result.ToString();
    }
}
