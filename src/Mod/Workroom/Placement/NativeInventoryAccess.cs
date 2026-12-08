using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

// Stateless discovery of durable scene/container roles; custody belongs to Storage.
internal static class NativeInventoryAccess
{
    private static WorkroomStorageState State => (WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).State;
    internal static IEnumerable<(string Key, GameGridInventory Grid)> SceneInventories()
    {
        foreach (var pair in SceneInventoryRoots())
            if (pair.Grid.GetParentItem() == null) yield return pair;
    }
    // Custody proofs must see even a malformed/parented official root. Transfer
    // destination discovery above intentionally keeps its narrower eligibility.
    internal static IEnumerable<(string Key, GameGridInventory Grid)> SceneInventoryRoots()
    {
        var e = EmporiumEntry.Instance; if (e == null) yield break;
        var seen = new HashSet<UiReference>();
        var store = PlayerStore.IsInstanceExist() ? PlayerStore.Instance : null;
        foreach (var pair in new (string, GameGridInventory?)[] {
            ("main", e.invElement), ("front", e.frontInvinvElement), ("back", e.backInvinvElement),
            ("counter", e.backInvinvElementCounter), ("showcase", e.showcaseElement),
            ("hidden", e.hiddenElement), ("bazar", e.bazarLeftinvElement),
            ("afterhour", e.afterhourInventory), ("hireling", e.hirelingInv),
            ("sold", e.soldElement), ("response", e.responseInventory),
            ("response_closable", e.responseInventoryClosable), ("trash", e.trashcanInvElement),
            ("storage", store?.Native().gridInv) })
            if (pair.Item2 != null && seen.Add(pair.Item2.ReferenceKey()))
                yield return (pair.Item1, pair.Item2);
        // Counter extensions keep their pages in native MachineryTabs. These
        // grids are scene inventories even when their tab is not selected.
        foreach (var pair in new[] { (Key: "front", Window: e.frontInvWindow), (Key: "back", Window: e.backInvWindow) })
        {
            if (pair.Window?.childElement is not MachineryTabs tabs) continue;
            for (var index = 0; index < tabs.count; index++)
                if (tabs.GetTabInventory(index) is GameGridInventory grid && seen.Add(grid.ReferenceKey()))
                    yield return (pair.Key + ".page." + index.ToString(System.Globalization.CultureInfo.InvariantCulture), grid);
        }
    }
    // Storage is a capability, not a list of item identifiers. Native machines
    // also carry CONTAINER_TAG (some even have a single grid), so exclude their
    // purpose before traversing contents. Mod hardware inherits native templates.
    internal static bool IsStorageContainer(GameItem item) =>
        item.IsTag("CONTAINER_TAG") && !item.IsGameItemType("MACHINE") &&
        !item.IsTag("STANDARD_MACHINE_TAG") && !item.IsTag("NESTABLE_DEVICE_TAG") &&
        !item.IsTag("CAGE_TAG") && !ComputerCase.IsCase(item) &&
        !ComponentCatalog.IsDedicatedMachine(item.identifier) && !ComponentNative.IsComponent(item);

    // Discover owned, ordinary storage grids even when empty or closed. Keep
    // durable container identities; never persist pointers or window names.
    internal static IEnumerable<(string Key, GameGridInventory Grid)> Inventories(bool includeLocked = false)
    {
        var pending = new Queue<(string Key, GameGridInventory Grid, int Depth)>();
        foreach (var pair in SceneInventories()) pending.Enqueue((pair.Key, pair.Grid, 0));
        var seen = new HashSet<UiReference>();
        while (pending.Count != 0)
        {
            var pair = pending.Dequeue();
            if (!seen.Add(pair.Grid.ReferenceKey()) || !includeLocked && pair.Grid.IsRemoveLocked()) continue;
            yield return (pair.Key, pair.Grid);
            if (pair.Depth >= 16) continue;
            foreach (var item in pair.Grid.childItems)
            {
                if (item == null || item.unitCount != 1 || item.uniqueId == 0 || !IsStorageContainer(item) ||
                    !WorkroomStorage.Contains(pair.Grid, item) || !GeneralHelper.IsItemOwned(item)) continue;
                var window = item.contentWindow;
                var key = "container:" + item.identifier + ":" + item.uniqueId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (window?.childElement is MachineryPanelRow row &&
                    item.IsGameItemType("STORAGE") && row.GetPanel("storage")?.content is MachineryTabs pages)
                {
                    var grids = row.children;
                    if (grids.Count != pages.count) continue;
                    var page = 0;
                    while (page < grids.Count && grids[page] is GameGridInventory grid &&
                        ReferenceEquals(grid, pages.GetTabInventory(page)) && ReferenceEquals(grid.GetParentItem(), item))
                        page++;
                    if (page != grids.Count) continue;
                    for (page = 0; page < grids.Count; page++)
                    {
                        var pageKey = page == 0 ? key : key + ".page." + page.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        pending.Enqueue((pageKey, (GameGridInventory)grids[page], pair.Depth + 1));
                    }
                    continue;
                }
                var children = window?.As<GraphNodeStorage>()?.children;
                if (children == null) continue;
                GameGridInventory? content = null; var ambiguous = false;
                foreach (var node in children)
                {
                    var inventory = node?.As<GameInventory>();
                    if (inventory == null) continue;
                    var grid = inventory.As<GameGridInventory>();
                    // Mixed socket/grid windows are device interfaces. A plain
                    // container must have one unambiguous, correctly parented grid.
                    if (grid == null || grid.GetParentItem()?.ReferenceKey() != item.ReferenceKey()) { ambiguous = true; break; }
                    if (content != null && content.ReferenceKey() != grid.ReferenceKey()) { ambiguous = true; break; }
                    content = grid;
                }
                if (!ambiguous && content != null)
                    pending.Enqueue((key, content, pair.Depth + 1));
            }
        }
    }
    internal static GameGridInventory? Inventory(string key)
    {
        var matches = Inventories().Where(p => p.Key == key).Take(2).ToArray();
        return matches.Length == 1 ? matches[0].Grid : null;
    }
    internal static string InventoryKey(GameInventory source)
    {
        var all = Inventories().ToArray();
        var key = all.FirstOrDefault(p => p.Grid.ReferenceKey() == source.ReferenceKey()).Key;
        return key != null && all.Count(p => p.Key == key) == 1 ? key : "";
    }

    internal static Dictionary<UiReference, string> CandidateGraph()
    {
        var graph = Inventories().ToArray();
        var unique = graph.GroupBy(pair => pair.Key, StringComparer.Ordinal)
            .Where(group => group.Count() == 1).Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        return graph.ToDictionary(pair => pair.Grid.ReferenceKey(), pair => unique.Contains(pair.Key) ? pair.Key : "");
    }

    // Used only inside one read-only list build. The complete source graph is
    // checked again before publishing that list; actual transfers still use
    // CanTransfer/Current and the storage coordinator's fresh commit guards.
    internal static bool CanReadCandidate(GameItem item, GameGridInventory source)
    {
        return WorkroomNativeContext.InventoryTransferAllowed() && State.Ready && item.unitCount == 1 &&
            WorkroomStorage.AcceptsIdentifier(item.identifier) && !source.IsRemoveLocked() &&
            WorkroomStorage.Contains(source, item) && GeneralHelper.IsItemOwned(item);
    }

    internal static bool CanTransfer(GameItem item)
    {
        var source = item?.parentInventory;
        return WorkroomNativeContext.InventoryTransferAllowed() && State.Ready && item != null && item.unitCount == 1 &&
            WorkroomStorage.AcceptsIdentifier(item.identifier) && source != null && !source.IsRemoveLocked() &&
            WorkroomStorage.Contains(source, item) && GeneralHelper.IsItemOwned(item) &&
            WorkroomStorage.Sources().Any(root => root.ReferenceKey() == source.ReferenceKey()) && InventoryKey(source).Length != 0;
    }

    internal static WorkroomStorageState.Origin Remember(GameItem item)
    {
        var source = item.parentInventory ?? throw new InvalidOperationException("物品来源变化。");
        return Remember(item, InventoryKey(source));
    }
    internal static WorkroomStorageState.Origin Remember(GameItem item, string key)
    {
        var shape = item.modifiedShape ?? item.shape;
        if (key.Length == 0 || shape == null) throw new InvalidOperationException("来源库存或位置不可识别。");
        return new() { Place = "shop", Inventory = key, X = shape.minX, Y = shape.minY,
            Orientation = shape.orientation, Flipped = shape.flipped };
    }
    internal static bool TryPlanBatch(IReadOnlyList<GameGridInventory> grids,
        IReadOnlyList<WorkroomItemCodec.Snapshot> batch,
        out BatchPacking.Placement[] placements, out (int X, int Y)[] origins)
    {
        var boards = new List<BatchPacking.Board>(); origins = new (int, int)[grids.Count];
        for (var i = 0; i < grids.Count; i++)
        {
            var grid = grids[i]; var shape = grid.inventoryShape;
            var w = shape.globalWidth; var h = shape.globalHeight;
            if (w <= 0 || h <= 0 || (long)w * h > 65536) throw new InvalidOperationException("柜台形状不可读取。");
            var free = new bool[w * h]; origins[i] = (shape.minX, shape.minY);
            // Native inventory masks are collision masks: ctor fills the
            // interior with 0 and sets outside to 1. Item masks use the inverse
            // meaning (nonzero is solid), so do not interpret both alike.
            for (var y = 0; y < h; y++) for (var x = 0; x < w; x++)
                free[y * w + x] = shape.Get(x + shape.minX, y + shape.minY) == 0;
            foreach (var item in grid.childItems)
            {
                if (item == null || !WorkroomStorage.Contains(grid, item)) continue;
                var occupied = item.modifiedShape ?? item.shape;
                for (var y = 0; y < h; y++) for (var x = 0; x < w; x++)
                {
                    var gx = x + shape.minX; var gy = y + shape.minY;
                    if (gx >= occupied.minX && gy >= occupied.minY &&
                        (long)gx < (long)occupied.minX + occupied.globalWidth &&
                        (long)gy < (long)occupied.minY + occupied.globalHeight && occupied.Get(gx, gy) != 0)
                        free[y * w + x] = false;
                }
            }
            boards.Add(new BatchPacking.Board { Width = w, Height = h, Free = free });
        }
        return BatchPacking.TryPlan(boards, batch.Select(s =>
            new BatchPacking.Part(s.Footprint.Width, s.Footprint.Height)).ToArray(), out placements);
    }

}
