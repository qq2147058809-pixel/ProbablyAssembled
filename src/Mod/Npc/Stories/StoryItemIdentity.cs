using System;
using System.Collections.Generic;
using System.Linq;
namespace PCExpansion;

// Queries only: never manufacture a saveable snapshot from these projections.
// Native graph edges and embedded snapshots both participate in identity checks.
internal static class StoryItemIdentity
{
    private static IEnumerable<GameItem> Items(IEnumerable<GameItem> roots)
    {
        var seen = new HashSet<UiReference>();
        var pending = new Stack<GraphNodeStorage>();
        foreach (var root in roots)
        {
            if (root == null) continue;
            pending.Push(root);
            while (pending.Count != 0)
            {
                var node = pending.Pop();
                if (!seen.Add(node.ReferenceKey())) continue;
                var item = node.As<GameItem>();
                if (item != null) yield return item;
                var children = node.As<GraphNodeStorage>()?.children;
                if (children != null)
                    for (var i = children.Count - 1; i >= 0; i--)
                        if (children[i] != null) pending.Push(children[i]);
            }
        }
    }

    internal static HashSet<int> Owned()
    {
#if FORMAL_DIAGNOSTICS
        using var timing = new FeedbackDiagnostics.Operation("LuoxiOwnedIdentities");
#endif
        var roots = new List<GameItem>();
        // Use the custody inventory set, which checks the outdoor afterhour
        // grid directly even when scene windows are hidden or locked.
        foreach (var item in WorkroomStorage.OwnedRoots()) if (item != null) roots.Add(item);
        var ids = new HashSet<int>();
        foreach (var item in Items(roots))
        {
            ids.Add(item.uniqueId);
            if (WorkroomMachineFacts.Read(item) is { } machine) ids.UnionWith(machine.StoredIdentities);
            foreach (var content in WorkroomCrateContents.Read(item)) ids.UnionWith(WorkroomItemCodec.Identities(content));
            var parts = WorkroomComponentParts.ReadComposition(item);
            if (parts != null) foreach (var part in parts) ids.UnionWith(WorkroomItemCodec.Identities(part));
        }
        return ids;
    }

}
