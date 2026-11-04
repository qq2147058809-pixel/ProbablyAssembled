namespace PCExpansion;

// Only the displayed profile name belongs here. Classification and percentages
// remain the existing MachineAssessment rules.
internal static class CaseDisplay
{
    internal static string? ProfileNameKey(string? label) => label switch
    {
        "整机" => "text.9c1b7c6f70ae",
        "刀把机" => "text.5c278353c0c4",
        "性价比机器" => "text.639bf4e1ec1f",
        _ => null
    };
}
