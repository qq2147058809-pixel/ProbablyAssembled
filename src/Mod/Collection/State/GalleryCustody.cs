using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

// Gallery history is by model. The storage record and saved native ID identify the physical copy.
internal static class GalleryCustody
{
    internal const string DisplayPlace = "gallery";
    private const string Purchased = "shops.gallery.purchased.";
    private const string Opened = "shops.gallery.opened.";

    internal static bool WasPurchased(CollectionLedger.Document ledger, string exhibitId) =>
        GalleryCatalog.Find(exhibitId) is { Index: < 3 } model &&
        ledger.Progress.Data.ContainsKey(Purchased + model.Key);

    internal static void MarkPurchased(CollectionLedger.Document ledger, string exhibitId)
    {
        if (GalleryCatalog.Find(exhibitId) is not { Index: < 3 } model)
            throw new ArgumentException("不是阿夜明售的旗舰展品。", nameof(exhibitId));
        ledger.Progress.Data[Purchased + model.Key] = "true";
    }

    internal static bool Discovered(CollectionLedger.Document ledger, string exhibitId) =>
        GalleryCatalog.Find(exhibitId) is { } model &&
        ledger.Progress.Data.ContainsKey((model.Index < 3 ? Purchased : Opened) + model.Key);

    internal static GalleryCatalog.Definition Draw(CollectionLedger.Document ledger, Func<int, int> draw)
    {
        var pool = GalleryCatalog.All.Skip(3).ToArray();
        var unseen = pool.Where(model => !Discovered(ledger, model.Id)).ToArray();
        var choices = unseen.Length == 0 ? pool : unseen;
        return choices[draw(choices.Length)];
    }

    internal static bool AdmitCabinet(WorkroomStorageState.Record record, HashSet<int> occupied)
    {
        var model = GalleryCatalog.Find(record.Item.Identifier);
        return model != null && record.Slot == model.Index.ToString(CultureInfo.InvariantCulture) &&
            WorkroomItemCodec.IsUnassembledSingle(record.Item) && occupied.Add(model.Index);
    }

    internal enum TrashArea { Outside, Discard, Bay }
    internal const string SmugglerBay = "smuggler_bay_mod";
    // COMPAT_REV13_154: REV16 ClearTrash keeps ordinary containers around a bay and
    // supplies a passthrough predicate when looking for a bay ancestor. REV13 stops
    // at the first intervening item. Inspect this policy once, at its native boundary.
    internal static readonly bool NestedBay = ReadsThroughContainers();
    private static bool ReadsThroughContainers()
    {
        var code = HarmonyLib.PatchProcessor.GetOriginalInstructions(
            HarmonyLib.AccessTools.DeclaredMethod(typeof(PlayerStore), "IsKeptInTrash", new[] { typeof(GameItem) }));
        for (var i = 1; i < code.Count; i++)
            if (code[i].operand is System.Reflection.MethodInfo method && method.DeclaringType == typeof(GraphUtils) &&
                method.Name == nameof(GraphUtils.FindParentType))
                return code[i - 1].opcode != System.Reflection.Emit.OpCodes.Ldnull;
        return false;
    }
    internal static bool InTrash(GameInventory? target) => Area(target) == TrashArea.Discard;

    internal static TrashArea Area(GameInventory? target)
    {
        var scene = EmporiumEntry.Instance;
        bool first = true, safe = true, previousBay = false, anyBay = false;
        bool Kept() => NestedBay ? anyBay : safe && previousBay;
        for (var inventory = target; inventory != null;)
        {
            if (ReferenceEquals(inventory, scene?.trashcanInvElement) || ReferenceEquals(inventory, scene?.trashInvElement))
                return Kept() ? TrashArea.Bay : TrashArea.Discard;
            var parent = Container(inventory);
            if (parent == null) break;
            if (ReferenceEquals(parent, scene?.trashcan))
                return Kept() ? TrashArea.Bay : TrashArea.Discard;
            var bay = parent.identifier == SmugglerBay;
            anyBay |= bay;
            safe &= bay || !first && previousBay;
            first = false;
            previousBay = bay;
            inventory = parent.parentInventory;
        }
        return TrashArea.Outside;
    }

    private static GameItem? Container(GameInventory inventory) => inventory.parent switch
    {
        null => null,
        GameItem owner => owner,
        PixelWindow window when window.parentItems.Count == 0 => null,
        PixelWindow window when window.parentItems.Count == 1 => window.parentItems[0],
        _ => inventory.GetParentItem()
    };

    // Cache only discovered copies. Ownership, actual custody, UID exclusions and
    // the moving selection are evaluated again on every preview. Commits scan live.
    private sealed class PreviewCopies
    {
        internal readonly WorkroomStorageState State;
        internal readonly EmporiumEntry Scene;
        internal readonly long Epoch, Revision;
        internal readonly Dictionary<string, (HashSet<int> Stored, List<GameItem> Native)> Models = new();
        internal PreviewCopies(WorkroomStorageState state, EmporiumEntry scene)
        { State = state; Scene = scene; Epoch = state.Epoch; Revision = state.Revision; }
    }
    private static PreviewCopies? previewCopies;
    internal static void InvalidatePreview() => previewCopies = null;

    internal static bool HasSurvivor(GameItem removing, HashSet<UiReference>? leaving = null,
        HashSet<int>? leavingIds = null, bool preview = false)
    {
        var state = WorkroomDriver.Current?.Storage.State;
        if (state == null || !state.Ready) return false;
        var identifier = removing.identifier;
        var epoch = state.Epoch;
        var revision = state.Revision;
        // Storage transitions can briefly show both representations of one native ID.
        // Neither pending custody nor the same physical identity is a spare copy.
        IEnumerable<int> StoredCopies() => state.Items.Where(record => record.Place is not ("cleanup" or "delivery") &&
                ItemSnapshotFacts.Get(record.Item).Identifiers.Contains(identifier))
            .SelectMany(record => WorkroomItemCodec.StoredNodes(record.Item))
            .Where(node => node.Identifier == identifier).Select(node => node.UniqueId);
        bool OtherId(int id) => id != removing.uniqueId && leavingIds?.Contains(id) != true;

        bool Survives(GameItem other) => other != null && other.identifier == identifier &&
            other.ReferenceKey() != removing.ReferenceKey() && (other.uniqueId == 0 || other.uniqueId != removing.uniqueId) &&
            (leaving == null || !leaving.Contains(other.ReferenceKey())) && leavingIds?.Contains(other.uniqueId) != true &&
            GeneralHelper.IsItemOwned(other) &&
            other.parentInventory != null && !(other is GameItemElement element && element.IsDestroyed()) && !InTrash(other.parentInventory);
        bool InInventory(GameItem item) => WorkroomStorage.Contains(item.parentInventory, item);
        bool LiveSurvivor(GameItem other) => Survives(other) && InInventory(other);

        // Native ownership covers the main shop, fixtures and their descendants. Also visit the
        // storage grid, extra counter pages and other scene inventories omitted by that API.
        // Their nested containers may still have no allocated ID, so a transfer-source list is insufficient.
        var scene = EmporiumEntry.Instance;
        bool Current() => state.SameOwner() && state.Epoch == epoch && state.Revision == revision;
        if (!preview || scene == null)
        {
            var found = StoredCopies().Any(OtherId) || scene?.GetAllOwnedItems().Any(LiveSurvivor) == true ||
                NativeInventoryAccess.SceneInventoryRoots().Any(root => root.Key != "sold" &&
                    GraphUtils.FindAllChildrenType<GameItem>(root.Grid, LiveSurvivor).Count != 0);
            return found && Current();
        }
        var cache = previewCopies;
        if (cache == null || !ReferenceEquals(cache.State, state) || !ReferenceEquals(cache.Scene, scene) ||
            cache.Epoch != epoch || cache.Revision != revision)
            previewCopies = cache = new PreviewCopies(state, scene);
        if (!cache.Models.TryGetValue(identifier, out var copies))
        {
            bool Match(GameItem item) => item != null && item.identifier == identifier;
            var native = scene.GetAllOwnedItems().Where(Match).Concat(NativeInventoryAccess.SceneInventoryRoots()
                .Where(root => root.Key != "sold")
                .SelectMany(root => GraphUtils.FindAllChildrenType<GameItem>(root.Grid, Match))).Distinct().Where(InInventory).ToList();
            copies = (StoredCopies().ToHashSet(), native);
            cache.Models[identifier] = copies;
        }
        return (copies.Stored.Any(OtherId) || copies.Native.Any(Survives)) &&
            ReferenceEquals(cache, previewCopies) && Current();
    }

    // A shop box stays in its original inventory until the reward and the complete writer
    // image are ready. A callback moving it elsewhere ends this attempt at that boundary.
    internal static bool TryOpen(GameItem box, Func<int, int> draw, out (string Id, bool Warning) exhibit)
    {
        exhibit = default;
        var storage = WorkroomDriver.Current?.Storage;
        var source = box?.parentInventory;
        if (storage == null || box == null || source == null) return false;
        return Open(storage, storage.State.Epoch, null, box, source, draw, out exhibit);
    }

    internal static bool TryOpen(string recordId, long epoch, Func<int, int> draw, out (string Id, bool Warning) exhibit)
    {
        exhibit = default;
        return WorkroomDriver.Current?.Storage is { } storage &&
            Open(storage, epoch, recordId, null, null, draw, out exhibit);
    }

    private static bool NativeSource(GameInventory source, GameItem box)
    {
        return box.identifier == GalleryCatalog.BoxId && box.unitCount == 1 && WorkroomStorage.Contains(source, box) &&
            GeneralHelper.IsItemOwned(box) && AccessibleSource(source);
    }

    private static bool AccessibleSource(GameInventory source)
    {
        if (InTrash(source) || !WorkroomNativeContext.InventoryTransferAllowed()) return false;
        var roots = NativeInventoryAccess.SceneInventoryRoots().Where(root => root.Key != "sold").Select(root => root.Grid).ToArray();
        for (var grid = source; grid != null && !grid.IsRemoveLocked();)
        {
            if (roots.Any(root => ReferenceEquals(root, grid))) return true;
            var parent = Container(grid);
            if (parent == null || !GeneralHelper.IsItemOwned(parent) || !WorkroomStorage.Contains(parent.parentInventory, parent)) break;
            grid = parent.parentInventory;
        }
        return false;
    }

    private static void ReturnDetachedBox(WorkroomStorageState state, long epoch,
        WorkroomItemCodec.Candidate original, GameInventory source, int identity)
    {
        var box = original.Root;
        bool SameOriginal() => original.SameOwner && state.SameOwner() && state.Epoch == epoch && box.uniqueId == identity &&
            box.identifier == GalleryCatalog.BoxId && box.unitCount == 1;
        bool DetachedHere() => SameOriginal() && box.parentInventory == null;
        bool SourceReady() => AccessibleSource(source) && !source.IsInsertLocked() &&
            GeneralHelper.MayPlayerInsertInto(source) && GeneralHelper.MayOwnershipAcceptItem(box, source);
        if (!DetachedHere()) return;
        try
        {
            if (!SourceReady() || !DetachedHere()) return;
            if (source.CheckInventorySlotStillValid(box, box.modifiedShape, box.modifiedState))
            {
                if (SourceReady() && DetachedHere()) source.UncheckedAccept(box);
            }
            else
            {
                // Grid search preserves the original orientation and only probes this source.
                var slot = source is GameGridInventory grid
                    ? WorkroomStorage.PlayerDeliverySlot(box, grid) ?? grid.TryFindOneValidInventorySlot(box, false)
                    : source.TryFindOneValidInventorySlot(box);
                if (slot != null && ReferenceEquals(slot.inventory, source) && ReferenceEquals(slot.item, box) &&
                    slot.targetItem == null && slot.numTransfer == 1 && slot.itemGridShape != null &&
                    source.CheckInventorySlotStillValid(box, slot.itemGridShape, box.modifiedState) && SourceReady() && DetachedHere())
                    slot.AcceptUnchecked();
            }
            if (!SameOriginal() || !WorkroomStorage.Contains(source, box))
                Core.Log?.Warning("开盒退回未在原来源确认同一 UID，本次不重试。");
        }
        finally
        {
            if (DetachedHere())
            {
                Core.Log?.Warning("开盒未提交且原位已不可用，本次原生交接结束。");
                WorkroomItemCodec.Destroy(original);
            }
        }
    }

    private static bool Open(WorkroomStorage storage, long epoch, string? recordId, GameItem? native,
        GameInventory? source, Func<int, int> draw, out (string Id, bool Warning) exhibit)
    {
        exhibit = default;
        var state = storage.State;
        bool Current() => GalleryContent.Enabled && ReferenceEquals(WorkroomDriver.Current?.Storage, storage) &&
            state.Ready && state.Epoch == epoch && state.SameOwner();
        FormalStoragePublication? attempted = null;
        string selected = "";
        var warning = false;
        var detachedOriginal = false;
        void Execute()
        {
            if (!Current()) return;
            var revision = state.Revision;
            WorkroomItemCodec.Candidate? original = null;
            WorkroomStorageState.Record? record = null;
            WorkroomItemCodec.Snapshot sealedBox;
            if (native != null)
            {
                try
                {
                    if (!NativeSource(source!, native) || state.OwnsNativeIdentity(native.GetUniqueID())) return;
                    original = new WorkroomItemCodec.Candidate { Root = native };
                    sealedBox = WorkroomItemCodec.Capture(native, out var nodes);
                    original.Nodes = nodes;
                }
                catch (Exception error) { Core.Log?.Warning("开盒读取原物失败：" + error); return; }
            }
            else
            {
                record = state.Find(recordId!);
                if (record is not { Place: "box" or "room" }) return;
                sealedBox = record.Item;
            }
            if (sealedBox.Identifier != GalleryCatalog.BoxId || !WorkroomItemCodec.IsUnassembledSingle(sealedBox) ||
                !Current() || state.Revision != revision) return;

            var ledger = state.Collection;
            var model = Draw(ledger, draw);
            if (!Current() || state.Revision != revision) return;
            WorkroomItemCodec.Snapshot reward;
            try
            {
                var candidate = new WorkroomItemCodec.Candidate { Root = ItemSetup.CreateNew(model.Id) };
                try
                {
                    candidate.Root.GetUniqueID();
                    GeneralHelper.SetItemOwned(candidate.Root, true);
                    reward = WorkroomItemCodec.Capture(candidate.Root, out var nodes);
                    candidate.Nodes = nodes;
                }
                finally { WorkroomItemCodec.Destroy(candidate); }
            }
            catch (Exception error) { Core.Log?.Warning("开盒创建展品失败：" + error); return; }

            if (reward.Identifier != model.Id || !WorkroomItemCodec.IsUnassembledSingle(reward) ||
                reward.Nodes[0].UniqueId == sealedBox.Nodes[0].UniqueId)
            {
                Core.Log?.Warning("开盒工厂未产生独立的展品原物。");
                return;
            }
            if (!Current() || state.Revision != revision || record != null && !ReferenceEquals(state.Find(record.Id), record)) return;
            var next = state.Items.Where(item => !ReferenceEquals(item, record)).ToList();
            next.Add(new WorkroomStorageState.Record { Place = "box", Item = reward });
            ledger.Progress.Data[Opened + model.Key] = "true";
            FormalStoragePublication proof;
            try { proof = storage.PrepareExternalCollectionReplacement(next, ledger, epoch, revision); }
            catch (Exception error) { Core.Log?.Warning("开盒准备入账失败：" + error); return; }
            selected = model.Id;
            if (native != null)
            {
                try
                {
                    if (!WorkroomItemCodec.Equivalent(sealedBox, WorkroomItemCodec.Capture(native)) || !NativeSource(source!, native)) return;
                }
                catch (Exception error) { Core.Log?.Warning("开盒移出前复核原物失败：" + error); return; }
                if (!Current() || state.Revision != revision) return;
                var detached = WorkroomTransferProtocol.Detach(() => source!.Expel(native),
                    () => WorkroomStorage.Contains(source, native), () => native.parentInventory != null);
                if (detached.Failure != null)
                {
                    warning = true;
                    Core.Log?.Warning("开盒移出回调异常，按原物实际归属结算：" + detached.Failure.Message);
                }
                if (detached.State != WorkroomTransferProtocol.DetachState.Detached) return;
                detachedOriginal = true;
                try
                {
                    if (native.uniqueId != sealedBox.Nodes[0].UniqueId || native.identifier != GalleryCatalog.BoxId || native.unitCount != 1)
                    {
                        Core.Log?.Warning($"开盒原物在移出后发生变化，原 UID={sealedBox.Nodes[0].UniqueId}，现 UID={native.uniqueId}，型号={native.identifier}，数量={native.unitCount}。");
                        return;
                    }
                    if (!Current() || state.Revision != revision) return;
                    attempted = proof;
                    storage.ApplyWithDetachedOriginal(proof, original!);
                }
                finally
                {
                    // A proven refusal can return the very same object to its still-valid position.
                    // An unknown writer image or a retired session must never mint a second box.
                    if (attempted == null || !proof.AppliedAfter && storage.InspectForwardPublication(proof) == CashRepairOutcome.NotCommitted)
                        ReturnDetachedBox(state, epoch, original!, source!, sealedBox.Nodes[0].UniqueId);
                }
                return;
            }
            if (!Current() || state.Revision != revision) return;
            attempted = proof;
            storage.ApplyExternalPublication(proof);
        }
        try { if (!storage.Pending) storage.TryRunCommand(Execute); }
        catch (Exception error) when (attempted != null || detachedOriginal)
        {
            warning = true;
            Core.Log?.Warning("展室开盒发布或清理异常：" + error);
        }
        // A listener may throw after committing. Read its actual image and never replay the draw.
        var committed = attempted != null && ReferenceEquals(WorkroomDriver.Current?.Storage, storage) &&
            state.SameOwner() && state.Epoch == epoch &&
            (attempted.AppliedAfter || storage.InspectForwardPublication(attempted) == CashRepairOutcome.Committed);
        if (committed) exhibit = (selected, warning);
        return committed;
    }
}
