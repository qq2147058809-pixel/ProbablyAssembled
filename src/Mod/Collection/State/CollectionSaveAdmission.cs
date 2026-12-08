using System;
using System.Collections.Generic;
using System.Linq;


namespace PCExpansion;

internal static class CollectionSaveAdmission
{
    // Save/storage admission boundary. An untracked first console physical can
    // be registered only after the entire native graph passes uniqueness and
    // custody checks. Existing rewards/identities are never replaced.
    internal static bool BeforeSave() => Check(false);
    internal static bool ForNativeSave() => Check(true);

    internal static bool BeforeStore(GameItem selected) => Check(false, selected);

    [ThreadStatic] private static bool removingDuplicates;

    private static bool Check(bool preparingNativeSave, GameItem? selected = null, bool allowRemoval = true)
    {
        if (removingDuplicates) return false;
        var state = (WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).State;
        try
        {
            var store = PlayerStore.IsInstanceExist() ? PlayerStore.Instance : null;
            if (store == null) return false;
            if (!(WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).SessionMatches(store) || WorkroomItemCodec.Restoring) return false;
            // A prior slot's error/model cannot decide whether this slot saves.
            // Bind validates the current session and preserves unreadable raw contents.
            if (!state.SameOwner()) state.Bind(store);
            if (state.Error != null) return false;
            state.ValidatePersisted();
            var epoch = state.Epoch; var revision = state.Revision;
            var ledger = state.Collection;
            var persisted = ledger;
            var registered = false;
            Dictionary<UiReference, (GameItem Item, CollectionLedger.Entry Original)>? duplicates = null;
            var native = new Dictionary<string, Physical>(StringComparer.Ordinal);
            foreach (var root in WorkroomStorage.OwnedRoots())
            {
                if (!CollectionProtection.ContainsFirstHall(root)) continue;
                var snapshot = WorkroomItemCodec.Capture(root, out var liveNodes);
                if (snapshot.Nodes.Count != liveNodes.Count)
                    throw new InvalidOperationException("收藏原生图与实体映射不完整。");
                var pointers = new Dictionary<int, UiReference>();
                for (var i = 0; i < liveNodes.Count; i++)
                {
                    if (snapshot.Nodes[i].UniqueId != liveNodes[i].uniqueId ||
                        !pointers.TryAdd(snapshot.Nodes[i].UniqueId, liveNodes[i].ReferenceKey()))
                        throw new InvalidOperationException("收藏原生图身份重复或实体映射不符。");
                }
                foreach (var item in Objects(snapshot, root.ReferenceKey(), pointers))
                {
#if FORMAL_R04
                    if (WorkroomDriver.Current?.CollectionRewards.IsUnclaimed(item.NativeId, item.Custodian) == true) continue;
#endif
                    var entry = ledger.Entries.Find(value => value.TypeId == item.Definition.TypeId);
                    if (entry == null)
                    {
                        if (root.parentInventory == null || !WorkroomStorage.Contains(root.parentInventory, root) ||
                            !GeneralHelper.IsItemOwned(root))
                            throw new InvalidOperationException("控制台收藏实物尚未确认归玩家所有。");
                        ledger = CollectionLedger.RegisterConsoleItem(ledger,
                            item.Broken ? item.Definition.BrokenId! : item.Definition.IntactId, item.NativeId);
                        entry = ledger.Entries.Single(value => value.TypeId == item.Definition.TypeId);
                        registered = true;
                    }
                    // Only a previously published identity can authorize deletion.
                    // A console registration proposed earlier in this scan cannot pick a winner.
                    if (allowRemoval && entry.EverObtained && entry.NativeId != item.NativeId &&
                        persisted.Entries.Exists(value => value.TypeId == entry.TypeId))
                    {
                        var loose = liveNodes.Find(node => node.ReferenceKey() == item.Custodian &&
                            node.uniqueId == item.NativeId && CollectionCatalog.Find(Core.Clean(node.identifier))?.TypeId == entry.TypeId);
                        if (loose != null)
                        {
                            duplicates ??= new();
                            duplicates[item.Custodian] = (loose, entry);
                            continue;
                        }
                    }
                    if (entry.Status != "external" || entry.NativeId != item.NativeId ||
                        entry.Condition != (item.Broken ? "broken" : "intact"))
                        throw new InvalidOperationException("原生收藏实物重复或保管归属未知。");
                    if (native.TryGetValue(entry.TypeId, out var previous))
                    {
                        // OwnedRoots includes containers and their children.
                        // A repeated view of the same entity is not a clone;
                        // equal saved uniqueIds on different entities still are.
                        if (previous.NativeId != item.NativeId || previous.Custodian != item.Custodian)
                            throw new InvalidOperationException("同类收藏出现在不同原生实体中。");
                    }
                    else native.Add(entry.TypeId, item);
                }
            }
            if (!state.SameOwner() || state.Epoch != epoch || state.Revision != revision)
                throw new InvalidOperationException("检查收藏归属期间存档会话或保管记录发生变化。");
            state.ValidatePersisted();
            if (duplicates != null)
            {
                var removedSelection = selected != null && duplicates.ContainsKey(selected.ReferenceKey());
                removingDuplicates = true;
                try
                {
                    foreach (var duplicate in duplicates.Values)
                    {
                        var original = duplicate.Original;
                        if (original.Status == "external" && !native.ContainsKey(original.TypeId) ||
                            original.Status == "owned" && state.Find(original.RecordId) == null)
                            throw new InvalidOperationException("未找到已登记的收藏原件，保留同款实物。");
                        RemoveLooseCopy(duplicate.Item, original, state, epoch, revision);
                    }
                }
                finally { removingDuplicates = false; }
                // Native Expel/Destroy can run other mods. Only the new graph may be admitted.
                return Check(preparingNativeSave, allowRemoval: false) && !removedSelection;
            }
            if (registered)
            {
                if (preparingNativeSave) state.RegisterCollectionsForSave(ledger, epoch, revision);
                else state.ReplaceCollections(state.Items.ToList(), ledger, epoch, revision);
            }
            return true;
        }
        catch (Exception error)
        {
            Core.Log?.Error("收藏校验未通过：" + error.Message);
            return false;
        }
    }

    private static void RemoveLooseCopy(GameItem copy, CollectionLedger.Entry original, WorkroomStorageState state,
        long epoch, long revision)
    {
        var source = copy.parentInventory;
        if (source == null || NativeInventoryAccess.InventoryKey(source).Length == 0 ||
            !WorkroomStorage.Contains(source, copy) || !GeneralHelper.IsItemOwned(copy))
            throw new InvalidOperationException("重复收藏未处于可移出的玩家库存。");
        var snapshot = WorkroomItemCodec.Capture(copy, out var nodes);
        var copyId = copy.uniqueId;
        if (!WorkroomItemCodec.IsUnassembledSingle(snapshot) || CollectionCatalog.Find(snapshot.Identifier)?.TypeId != original.TypeId ||
            snapshot.Nodes[0].UniqueId != copyId || copyId == original.NativeId || !Current() || !WorkroomStorage.Contains(source, copy))
            throw new InvalidOperationException("重复收藏不是可单独销毁的同款实物。");

        var candidate = new WorkroomItemCodec.Candidate { Root = copy, Nodes = nodes };
        var detached = WorkroomTransferProtocol.Detach(() => source.Expel(copy),
            () => WorkroomStorage.Contains(source, copy), () => copy.parentInventory != null);
        if (!Current() || detached.State != WorkroomTransferProtocol.DetachState.Detached)
            throw new InvalidOperationException("重复收藏移出库存未完成。", detached.Failure);
        WorkroomItemCodec.Destroy(candidate);
        Core.Log?.Msg($"已清除重复收藏 {original.TypeId}（{copyId}），保留登记原件 {original.NativeId}。");

        bool Current() => state.SameOwner() && state.Epoch == epoch && state.Revision == revision;
    }

    private readonly struct Physical
    {
        internal Physical(CollectionCatalog.Definition definition, int nativeId, bool broken, UiReference custodian)
        { Definition = definition; NativeId = nativeId; Broken = broken; Custodian = custodian; }
        internal CollectionCatalog.Definition Definition { get; }
        internal int NativeId { get; }
        internal bool Broken { get; }
        internal UiReference Custodian { get; }
    }

    private static IEnumerable<Physical> Objects(WorkroomItemCodec.Snapshot snapshot, UiReference custodian,
        IReadOnlyDictionary<int, UiReference>? nativeNodes = null)
    {
        foreach (var node in snapshot.Nodes)
        {
            var holder = nativeNodes != null && nativeNodes.TryGetValue(node.UniqueId, out var pointer)
                ? pointer : custodian;
            var definition = CollectionCatalog.Find(node.Identifier);
            if (definition != null)
                yield return new Physical(definition, node.UniqueId, CollectionCatalog.IsBroken(node.Identifier), holder);
            // Body aliases the outer machine identity under ValidateInfoCore;
            // it is not an additional collectible. Detached payloads below are
            // held by their nearest actual native node, not by a fabricated ID.
            foreach (var child in node.SlotItems.Concat(node.Composition ?? new List<WorkroomItemCodec.Snapshot>())
                         .Concat(node.Machine?.Parts.Select(part => part.Item) ?? Enumerable.Empty<WorkroomItemCodec.Snapshot>()))
                foreach (var item in Objects(child, holder)) yield return item;
        }
    }
}
