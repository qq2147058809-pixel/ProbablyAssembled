namespace PCExpansion.Presentation.Workroom;

// Mod formats localized numbers once through the existing language service.
internal sealed class BatchRecyclingInput
{
    internal readonly int SourceCount;
    internal readonly string Summary, ReasonText, EmptyText;
    internal readonly bool Allowed;
    internal BatchRecyclingInput(int count, string summary, string reason, string empty, bool allowed)
    { SourceCount = count; Summary = summary; ReasonText = reason; EmptyText = empty; Allowed = allowed; }
}
internal sealed class BatchRecyclingDisplay
{
    internal readonly string Summary;
    internal readonly bool Allowed;
    internal BatchRecyclingDisplay(string summary, bool allowed) { Summary = summary; Allowed = allowed; }
}
internal static class BatchRecyclingPresentation
{
    internal static BatchRecyclingDisplay Build(BatchRecyclingInput input)
    {
        if (input.SourceCount == 0) return new(input.EmptyText, false);
        return new(input.Summary + (!input.Allowed && input.ReasonText.Length != 0 ? "\n" + input.ReasonText : ""), input.Allowed);
    }
}
