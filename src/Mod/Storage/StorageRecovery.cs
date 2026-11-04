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

    // Explicit observation/cleanup of the same receipts. This never invokes
    // Driver.RecoverProcessing, Expel, Accept, Restore, or a deferred SaveGame.
    internal bool RecoverPending()
    {
        if (busy) return false;
        if (batch != null)
        {
            if (BatchInputValid(batch)) return false;
            try { CancelBatch(); }
            catch (Exception failure) { Core.Log?.Warning("原批存调度仍待停止：" + failure); return false; }
            if (batch != null) return false;
        }
        if (active != null && !SessionMatches(active)) return false;
        if (!RecoverPlacementCustody()) return false;
        busy = true;
        try
        {
            if (!RecoverCandidateCleanup()) return false;
            if (active == null)
                return batchCustody == null && !writer.Pending;
            if (!State.Ready) return false;
            if (batchCustody is { } chunk && !FinishBatchCustody(chunk)) return false;
            return nativePlacement == null && batchCustody == null && !CandidateCleanupPending;
        }
        catch (Exception failure)
        {
            Core.Log?.Warning("储物原凭据仍未完成：" + failure);
            return false;
        }
        finally { busy = false; }
    }

    internal bool BeforeSave()
    {
        if (!RecoverPending()) { Notify("recovery"); return false; }
        if (!Bound) return true;
        if (Busy || Pending) { Notify("recovery"); return false; }
        return CollectionSaveAdmission.BeforeSave();
    }

    // Loading may discard completed, unsaved edits. Only live custody and
    // actually executing work refuse retirement; no save is initiated here.
    internal bool BeforeSessionChange()
    {
        if (busy) return false;
        if (batch != null)
            try { CancelBatch(); }
            catch (Exception failure) { Core.Log?.Warning("原批存调度仍待停止：" + failure); return false; }
        return RecoverPending() && !Pending;
    }
}
