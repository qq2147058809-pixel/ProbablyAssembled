using System;
using System.Collections.Generic;

namespace PCExpansion;

// The reservation catalog counts loose stock, never installed children or pending transfers.
internal static class WorkroomOwnedCounts
{
    private static bool CatalogPart(string id) =>
        ComponentCatalog.Find(id) is { Broken: false, Owner.IsCase: false };

    internal static Dictionary<string, int>? Read(WorkroomDriver owner)
    {
        var runtime = owner.Placement;
        var storage = owner.Storage;
        if (!storage.State.Ready || storage.Busy || storage.CandidateCleanupPending) return null;
        try
        {
            var candidates = runtime.Candidates(PlacementSource.All, CatalogPart);
            if (!candidates.Complete) return null;
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var candidate in candidates.Items)
            {
                var item = candidate.Item;
                if (item.Count != 1 || !CatalogPart(item.Identifier) ||
                    !WorkroomComponentAssembly.Intact(item)) continue;
                counts.TryGetValue(item.Identifier, out var previous);
                counts[item.Identifier] = checked(previous + 1);
            }
            return counts;
        }
        catch (Exception ex)
        {
            Core.Log?.Warning("[预订库存数量] 无法完整读取，显示未就绪：" + ex.Message);
            return null;
        }
    }
}
