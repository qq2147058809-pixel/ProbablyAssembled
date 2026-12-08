namespace PCExpansion.Presentation.Collection;

// Presentation receives completed facts/text. Mod performs localization once.
internal static class CollectionBusinessPresentation
{
    internal static string ResponseKey(string action, bool committed) =>
        committed ? action == "accept" ? "accepted" : "complete" : action == "accept" ? "accept_pending" : "unresolved";
    internal static string Offer(string text, string letter, string signature) =>
        letter.Length == 0 ? text : text + "\n\n" + letter + "\n——" + signature;
}
