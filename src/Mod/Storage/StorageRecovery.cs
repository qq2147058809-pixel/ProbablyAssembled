using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.FormalR02;

namespace PCExpansion;

internal sealed partial class WorkroomStorage
{
    // A failed codec restore may have no complete root yet. Its original
    // candidate, including partial nodes and destruction witnesses, stays here.
    private readonly HashSet<NativeItemCodec.Candidate> failedCandidates = new();
    internal bool CandidateCleanupPending => failedCandidates.Count != 0;
    internal void RetainCandidateCleanup(NativeItemCodec.Candidate candidate) => failedCandidates.Add(candidate);
    internal void CompleteCandidateCleanup(NativeItemCodec.Candidate candidate) => failedCandidates.Remove(candidate);

    internal bool RecoverCandidateCleanup()
    {
        foreach (var candidate in failedCandidates.ToArray())
        {
            if (!candidate.SameOwner) return false;
            NativeItemCodec.Destroy(candidate);
        }
        return failedCandidates.Count == 0;
    }

    // Drop only unfinished transfer records. Never repeat native transfer effects.
    internal bool RecoverPending()
    {
        if (busy || batch != null) return false;
        if (!Bound || !State.Ready) return !Bound;
        // An interrupted transfer is finished, not replayed. Dropping only its
        // reserved storage record prevents recreating a possibly delivered item.
        var current = writer.ManagedView();
        var abandoned = current.Items.Where(record => record.Place is "cleanup" or "delivery").Select(record => record.Id).ToHashSet();
        if (abandoned.Count != 0)
        {
            var ledger = CollectionStateCodec.Parse(current.Collection);
            foreach (var entry in ledger.Entries.Where(entry => abandoned.Contains(entry.RecordId)))
            {
                entry.Status = "external"; entry.RecordId = "";
            }
            var next = new WorkroomStorageState.Document { Version = current.Version, Extra = current.Extra,
                Items = current.Items.Where(record => !abandoned.Contains(record.Id)).ToList(),
                Collection = (Newtonsoft.Json.Linq.JObject)WorkroomJson.Token(ledger) };
            WorkroomStorageState.ValidateFormal(next);
            writer.CommitManaged(next);
            Core.Log?.Warning("本次未完成物品交接已结束，不自动补发或找回：" + abandoned.Count);
        }
        nativePlacement = null; batchCustody = null; failedCandidates.Clear();
        return true;
    }

    internal bool BeforeSave() => !Bound || BatchServiceWorkroomHost.FlushAll(driver) && RecoverPending() && CollectionSaveAdmission.ForNativeSave();

    // Native session changes do not wait for storage business recovery.
    internal bool BeforeSessionChange() => true;
}
