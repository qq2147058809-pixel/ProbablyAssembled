namespace PCExpansion.Presentation.Collection;

// The Mod localizes exactly once using the existing acquisition keys. Feedback
// is chosen after settlement and cannot alter a reward's business outcome.
internal static class CollectionRewardPresentation
{
    internal static string CompletionKey(bool scavenging, bool storage, bool boxed) =>
        scavenging ? "collection.acquisition.scavenged" :
        storage ? "collection.acquisition.unboxed" :
        boxed ? "collection.acquisition.counter_full_box" : "collection.acquisition.received";
}
