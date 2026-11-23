using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

internal sealed partial class PlacementAdapter
{
    internal bool CollectRecycling(PlacementRuntime runtime, IReadOnlyList<PlacementCandidate> candidates,
        long expected, List<string> acquired)
    {
        if (!Available(expected) || candidates.Count == 0 || !BeginQuery() || candidates.Any(candidate =>
            !runtime.Current(candidate) || !Current(candidate, false) ||
            !BatchRecyclingAdapter.Eligible(candidate.Item))) return false;
        var revision = State.Revision;
        foreach (var candidate in candidates)
        {
            // Only this command's successful acquisitions advance revision.
            // Native callbacks still pass the existing session/custody checks.
            if (!SessionCurrent || !Current(candidate, true, revision)) return false;
            var id = candidate.Id;
            if (candidate.Origin == PlacementSource.Shop)
            {
                if (!WorkroomItemCodec.Equivalent(candidate.Item, WorkroomItemCodec.Capture(candidate.Native!)) ||
                    !Current(candidate, true, revision)) return false;
                if (!driver.Storage.AcquirePlacement(runtime, candidate.Native!, out id)) return false;
                revision = State.Revision;
            }
            acquired.Add(id);
        }
        return true;
    }
}
