using System.Collections.Generic;
using System.Text;

namespace PCExpansion.Presentation.Workroom;

// Text is already localized by Mod. This layer only calculates the display; it never reads game state.
internal sealed class RepairMaterialLine
{
    internal readonly string Name, RequiredOwned;
    internal RepairMaterialLine(string name, string requiredOwned)
    { Name = name; RequiredOwned = requiredOwned; }
}

internal sealed class RepairLabels
{
    internal readonly string Object, Materials, Cost, Result, Notes, None;
    internal RepairLabels(string @object, string materials, string cost, string result, string notes, string none)
    { Object = @object; Materials = materials; Cost = cost; Result = result; Notes = notes; None = none; }
}

internal sealed class MachineRepairInput
{
    internal readonly string ObjectName, Heading, Outcome, FullText;
    internal readonly bool Allowed;
    internal readonly IReadOnlyList<RepairMaterialLine> Materials;
    internal readonly RepairLabels Labels;
    internal MachineRepairInput(string objectName, string heading, string outcome, string fullText, bool allowed,
        IReadOnlyList<RepairMaterialLine> materials, RepairLabels labels)
    {
        ObjectName = objectName; Heading = heading; Outcome = outcome; FullText = fullText;
        Allowed = allowed; Materials = materials; Labels = labels;
    }
}

internal sealed class MachineRepairDisplay
{
    internal readonly string RichText, Status;
    internal readonly bool Allowed;
    internal MachineRepairDisplay(string richText, string status, bool allowed)
    { RichText = richText; Status = status; Allowed = allowed; }
}

internal static class MachineRepairPresentation
{
    internal static MachineRepairDisplay Build(MachineRepairInput input)
    {
        var text = new StringBuilder();
        void Section(string label) => text.Append("<size=11><b><color=#E0C778>").Append(Escape(label))
            .Append("</color></b></size>\n");
        Section(input.Labels.Object);
        text.Append(Escape(input.ObjectName.Length == 0 ? input.Labels.None : input.ObjectName)).Append("\n\n");
        if (input.Materials.Count > 0)
        {
            Section(input.Labels.Materials);
            foreach (var material in input.Materials)
                text.Append(Escape(material.Name)).Append('\n').Append("<align=right>")
                    .Append(Escape(material.RequiredOwned)).Append("</align>\n");
            text.Append('\n');
        }
        if (input.Heading.Length > 0)
        {
            Section(input.Labels.Cost);
            text.Append("<align=right>").Append(Escape(input.Heading)).Append("</align>\n\n");
        }
        Section(input.Outcome.Length > 0 ? input.Labels.Result : input.Labels.Notes);
        var outcome = input.Outcome.Length > 0 ? input.Outcome : input.FullText;
        text.Append(Escape(outcome));
        return new MachineRepairDisplay(text.ToString(), input.Allowed ? "" : outcome, input.Allowed);
    }

    private static string Escape(string value)
    {
        var result = new StringBuilder();
        foreach (var character in value)
            result.Append(character == '<' ? "<noparse><</noparse>" : character == '>' ? "<noparse>></noparse>" : character.ToString());
        return result.ToString();
    }
}
