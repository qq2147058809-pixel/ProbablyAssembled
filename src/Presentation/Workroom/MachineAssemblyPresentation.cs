namespace PCExpansion.Presentation.Workroom;

internal sealed class MachineAssemblyText
{
    internal readonly string Header, Summary, Detection, Status;
    internal MachineAssemblyText(string header, string summary, string detection, string status)
    { Header = header; Summary = summary; Detection = detection; Status = status; }
}
internal sealed class MachineAssemblyDisplay
{
    internal readonly string Summary, Status;
    internal MachineAssemblyDisplay(string summary, string status) { Summary = summary; Status = status; }
}
internal static class MachineAssemblyPresentation
{
    private static string Escape(string text) => text.Replace("<", "＜").Replace(">", "＞");
    internal static MachineAssemblyDisplay Build(MachineAssemblyText text)
    {
        var content = text.Summary + (text.Detection.Length == 0 ? "" : "\n" + text.Detection);
        return new MachineAssemblyDisplay("<color=#E0C778><b>" + Escape(text.Header) + "</b></color>\n" + Escape(content), text.Status);
    }
}
