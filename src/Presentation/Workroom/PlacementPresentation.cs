using System.Collections.Generic;
using System.Linq;

namespace PCExpansion.Presentation.Workroom;

internal static class PlacementPresentation
{
    // All localization and numeric formatting happen once with real typed values in Mod.
    internal static string JoinMessages(string lead, IEnumerable<string> messages) =>
        lead + string.Concat(messages.Select(message => "\n" + message));
    internal static string CandidateDetails(string tier, string state, string source, string instance, string capacity, string configuration) =>
        string.Join(" · ", new[] { tier, state, source, instance, capacity, configuration }.Where(value => value.Length != 0));
}
