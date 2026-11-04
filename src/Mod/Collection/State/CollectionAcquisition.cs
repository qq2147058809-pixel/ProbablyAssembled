using System;

namespace PCExpansion;

/// <summary>Committed acquisition facts and typed hooks used by their actual business owners.</summary>
internal static class CollectionAcquisition
{
    private static WorkroomStorageState State => (WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).State;
    private static WorkroomStorageState? cachedState;
    private static long cachedEpoch = -1, cachedRevision = -1;
    private static CollectionLedger.Document cached = new();
    // Committed read-only projection; writers isolate DTOs and advance the state revision.
    internal static CollectionLedger.Document Current
    {
        get
        {
            var state = State;
            if (!ReferenceEquals(cachedState, state) || cachedEpoch != state.Epoch || cachedRevision != state.Revision)
            {
                cached = state.Collection;
                cachedState = state; cachedEpoch = state.Epoch; cachedRevision = state.Revision;
            }
            return cached;
        }
    }
    internal static bool Ready => State.Ready;
    internal static int Day => StoreStation.GetDayCounter();
    internal static bool Has(string slug) => Ready && CollectionProgress.Has(Current, slug);
    internal static bool Ever(string slug) => Ready && CollectionProgress.Ever(Current, slug);
    internal static bool CoinEligible => Ready && Day >= 30 && Current.Progress.MiningDays.Count >= 7 && Current.Progress.Coins.Count >= 3;
    internal static bool BoxReward(int id) => Ready && Current.Progress.Boxes.TryGetValue(id, out var box) && box.Reward.Length != 0 && !box.Opened;
    internal static string PityText(string typeId)
    {
        var slug = typeId.Substring(CollectionProgress.Prefix.Length);
        var maximum = CollectionProgress.PityMaximum(slug);
        if (maximum == 0 || Has(slug)) return "";
        Current.Progress.Attempts.TryGetValue(slug, out var count);
        return "\n" + LanguageText.Get("collection.acquisition.pity", count, maximum);
    }
    // Called within the existing material-consumption publication, never afterward.
    internal static void RecordRepair(CollectionLedger.Document ledger, WorkroomItemCodec.Snapshot original, bool bareT3 = false)
    {

        ledger.Progress.Repaired.Add(original.Nodes[0].UniqueId);
        if (bareT3) ledger.Progress.BareCaseT3Repaired = true;
    }
    internal static void OpenBox(CollectionLedger.Document ledger, WorkroomItemCodec.Snapshot box)
    {
        if (ledger.Progress.Boxes.TryGetValue(box.Nodes[0].UniqueId, out var receipt)) receipt.Opened = true;
    }
}
