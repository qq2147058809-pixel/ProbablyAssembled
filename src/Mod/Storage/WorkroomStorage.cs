using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using HarmonyLib;

namespace PCExpansion;

/// <summary>库存交接单线程执行；失败记录和候选实体有唯一保管者。</summary>
internal sealed partial class WorkroomStorage
{
    private readonly WorkroomDriver driver;
    private PCExpansion.FormalR02.FormalStorage writer = new();
    private PlayerStore? active;
    internal PCExpansion.FormalR02.FormalStorage Writer => writer;
    internal WorkroomStorageState State { get; }
    internal WorkroomStorage(WorkroomDriver driver)
    { this.driver = driver; State = new WorkroomStorageState(this); }
    internal bool Bound => active != null;
    internal bool SessionMatches(PlayerStore store) => ReferenceEquals(active, store) && driver.SaveSession.Current(store);
    internal bool Ready => State.Ready;
    internal bool Pending => busy || batch != null || nativePlacement != null || batchCustody != null || CandidateCleanupPending || writer.Pending;

    internal void BeginLoad()
    {
        active = null;
        writer = new PCExpansion.FormalR02.FormalStorage();
        State.Unbind();
    }
    internal void SessionReady(PlayerStore store)
    {
        if (!driver.SaveSession.Current(store))
            throw new InvalidOperationException("正式原生会话尚未就绪。");
        if (active != null && !ReferenceEquals(active, store))
            throw new InvalidOperationException("旧储物会话尚未结束。");
        writer.Bind(store);
        active = store;
        State.Bind(store);
    }
    internal void PrepareRelease() => SessionLeaving();
    internal void SessionLeaving()
    {
        try { BatchServiceWorkroomHost.CloseAll(driver); CancelBatch(); }
        finally
        {
            // Revoke the old batch/session before any later callback can run.
            batch = null; nativePlacement = null; batchCustody = null;
            failedCandidates.Clear(); active = null; busy = false;
            State.Unbind();
        }
    }
    internal void Release() => SessionLeaving();
    internal void WorldChanged(PlayerStore store)
    {
        if (!SessionMatches(store)) return;
        var cancelled = batch != null && !busy && !BatchInputValid(batch) ? CancelBatch() : null;
        RecoverPending();
#if FORMAL_R04
        if (cancelled != null) driver.CollectionBusiness.StorageBatchReleased(cancelled.Epoch);
#endif
    }
    internal string? StoreNative(GameItem item) => AcquireNative(item, notifyStored: true);
    internal string? AcquireNative(GameItem item, bool notifyStored)
    {
        var identity = item.uniqueId;
        if (!RecoverPending() || !driver.Placement.AcquireNative(item, notifyStored)) return null;
        return State.Items.Single(record => record.Item.Nodes[0].UniqueId == identity).Id;
    }
    internal bool DeliverNative(string id) => RecoverPending() && driver.Placement.ReturnToShop(id, State.Epoch);

    private bool busy;
    private long lastSlowLog;
    internal bool Busy => IsBusy(null);
    private bool IsBusy(StoreBatch? owner, object? storyLease = null) => busy || batchCustody != null || (batch != null && !ReferenceEquals(batch, owner)) ||
        WorkroomDriver.RepairPublicationPending ||
        (storyLease == null ? driver.ForeignTransfersPending || driver.StoryTransferPending :
            driver.StoryCustodyCommandBlocked(driver.StoryTransfers, storyLease));
    internal static string Text(string name, params object[] args) => LanguageText.Get("workroom.storage." + name, args);
    internal string Message { get; private set; } = "";
    internal long MessageUntil { get; private set; }

    internal void Notify(string name) => NotifyFrom(driver.RoomAudio, name);
    internal void NotifyFrom(RoomAudioRuntime? audio, string name)
    { Message = Text(name); MessageUntil = NativeGameAccess.Clock + 5000; audio?.Notice(name); }

    internal void NotifyHandbook() => NotifyText(LanguageText.Get("workroom.storage.read_handbook_in_shop"));

    internal void NotifyText(string text)
    { Message = text; MessageUntil = NativeGameAccess.Clock + 5000; }

    private bool HasMaintenanceExceptSave => batchCustody != null || CandidateCleanupPending || State.PendingRecords.Count != 0;

    internal static IEnumerable<GameGridInventory> Sources()
    {
        if (!WorkroomNativeContext.InventoryTransferAllowed()) yield break;
        // Includes verified native storage containers; installed hardware and
        // any locked ancestor remain outside the transfer source graph.
        foreach (var pair in NativeInventoryAccess.Inventories()) yield return pair.Grid;
    }

    internal static IEnumerable<GameGridInventory> PlayerTargets()
    {
        if (!WorkroomNativeContext.InventoryTransferAllowed()) yield break;
        var entry = EmporiumEntry.Instance;
        if (entry == null) yield break;
        // Native TryAddToPlayerInv starts at back (player counter), then main.
        // Its third showcase fallback is deliberately outside this delivery.
        if (entry.backInvinvElement != null) yield return entry.backInvinvElement;
        if (entry.invElement != null && entry.invElement.ReferenceKey() != entry.backInvinvElement?.ReferenceKey())
            yield return entry.invElement;
    }

    // Story returns follow the native owned-item inventory list (including the
    // hidden compartment), rather than the workroom drag source whitelist.
    // Only scene inventories participate: a component installed in another
    // item must first be removed normally. Never traverse/expel its parent item.
    internal static IEnumerable<GameInventory> StorySources()
    {
        var owned = EmporiumEntry.Instance?.GetAllOwnedItems();
        if (owned == null) yield break;
        var seen = new HashSet<UiReference>();
        foreach (var item in owned)
        {
            if (item == null || !GeneralHelper.IsItemOwned(item)) continue;
            var source = item.parentInventory;
            if (source == null || source.IsRemoveLocked() || source.GetParentItem() != null ||
                !Contains(source, item) || !seen.Add(source.ReferenceKey())) continue;
            yield return source;
        }
    }

    private static bool IsStorySource(GameInventory? source, GameItem item, HashSet<UiReference> sources) =>
        source != null && !source.IsRemoveLocked() && source.GetParentItem() == null &&
        Contains(source, item) && GeneralHelper.IsItemOwned(item) &&
        sources.Contains(source.ReferenceKey());

    internal static SlotMarker? PlayerDeliverySlot(GameItem item)
    {
        foreach (var target in PlayerTargets())
        {
            if (target.IsInsertLocked() || !GeneralHelper.MayPlayerInsertInto(target)) continue;
            var marker = PlayerDeliverySlot(item, target);
            if (marker != null) return marker;
        }
        return null;
    }

    internal static SlotMarker? PlayerDeliverySlot(GameItem item, GameGridInventory target)
    {
        var shape = item.modifiedShape ?? item.shape;
        var grid = target.inventoryShape;
        // The installed keepOrientation planner resets rotation and flip.
        // Let native admission validate each position of the original pose.
        for (var y = grid.minY; y <= grid.maxY; y++)
            for (var x = grid.minX; x <= grid.maxX; x++)
            {
                var proposed = new GridShapeBuilder(shape).SetPosition(x, y).Build();
                var marker = target.TryInventorySlot(item, item.unitCount, proposed, item.modifiedState);
                if (marker != null && marker.inventory != null && marker.inventory.ReferenceKey() == target.ReferenceKey() &&
                    marker.targetItem == null && marker.numTransfer == item.unitCount && marker.IsValid() &&
                    marker.itemGridShape.orientation == shape.orientation && marker.itemGridShape.flipped == shape.flipped &&
                    GeneralHelper.MayOwnershipAcceptItem(item, target) &&
                    target.CheckInventorySlotStillValid(item, marker.itemGridShape, item.modifiedState)) return marker;
            }
        return null;
    }

    internal static bool AcceptsBoxItem(string identifier) =>
        !BatchServiceWorkroomHost.IsMachine(identifier) && AcceptsIdentifier(identifier);

    // Admission only. Existing records remain readable and withdrawable.
    internal static bool AcceptsIdentifier(string? identifier) => identifier != null &&
        (GalleryCatalog.IsItem(identifier) || BatchServiceWorkroomHost.AcceptsIdentifier(identifier) || CollectionCatalog.Find(identifier) != null || ComponentCatalog.Find(identifier) != null ||
#if FORMAL_R04
        identifier == PortableLaptop.Id || identifier == ProductionMaterialCrate.Id || ProductionCatalog.IsDieSupply(identifier) ||
        identifier == ServerRoomMiningModel.ArrayCoprocessor || ServerRoomMachine.TryDefinition(identifier, out _) ||
#endif
        WorkroomComponentTemplates.TryPart(identifier, out _, out _, out _) ||
        ElectronicsStorageAdmission.Accepts(identifier) || ProductionCycleMachine.IsTurboTool(identifier) ||
        identifier is "common_electronic" or "wire" or "nuts_metal" or "printer_plastic" or
            "scrap_metal" or "metal_ingot");

    internal static bool Contains(GameInventory? inventory, GameItem item)
    {
        if (inventory == null || item.As<GameItemElement>() is { } element && element.IsDestroyed() ||
            item.parentInventory == null || inventory.ReferenceKey() != item.parentInventory.ReferenceKey()) return false;
        var children = inventory.childItems;
        for (var i = 0; i < children.Count; i++) if (children[i] != null && children[i].ReferenceKey() == item.ReferenceKey()) return true;
        return false;
    }

    private bool CheckStore(GameItem item, HashSet<UiReference>? storySources = null, StoreBatch? transfer = null, object? storyLease = null)
    {
        var audio = transfer != null ? transfer.Audio : driver.RoomAudio;
        var stage = "state";
        var sourcePointer = UiReference.Zero;
        var count = 0;
        bool Refuse(string reason)
        {
            NotifyFrom(audio, reason);
            // One boundary record per refused drop, never a per-frame probe.
            Core.Log?.Warning($"[储物拒收] reason={reason}; stage={stage}; item={item?.ReferenceKey()}; source={sourcePointer}; count={count}");
            return false;
        }
        try
        {
            if (storySources == null && !WorkroomNativeContext.InventoryTransferAllowed()) return Refuse("unavailable");
            if (!State.Ready) return Refuse(State.Error ?? "unavailable");
            if (IsBusy(transfer, storyLease) || CandidateCleanupPending) return Refuse("recovery");
            stage = "item";
            if (item == null) return Refuse("refused");
            count = item.unitCount;
            if (count <= 0) return Refuse("refused");
            if (count != 1) return Refuse("single_only");
            if (!AcceptsBoxItem(item.identifier)) return Refuse("unsupported_item");
            stage = "ownership";
            // Call the same native check used by GetAllOwnedItems. Do not
            // convert a native exception into a misleading "not owned" result.
            if (!GeneralHelper.IsItemOwned(item)) return Refuse("not_owned");
            stage = "source";
            var source = item.parentInventory;
            sourcePointer = source?.ReferenceKey() ?? UiReference.Zero;
            if (source == null || !Contains(source, item)) return Refuse("source_changed");
            if (source.IsRemoveLocked() ||
                (storySources != null ? !IsStorySource(source, item, storySources) : !Sources().Any(root => root.ReferenceKey() == sourcePointer)))
                return Refuse("source_unsupported");
            return true;
        }
        catch (Exception ex)
        {
            Core.Log?.Error($"[储物拒收] 条件检查异常；stage={stage}; item={item?.ReferenceKey()}; source={sourcePointer}; count={count}：{ex}");
            NotifyFrom(audio, "failed");
            return false;
        }
    }

    // Story grants use the same native receipt as placement. Every original
    // source remains reachable before reservation and the first Expel.
    internal bool StoreStoryBatch(IReadOnlyList<GameItem> items, StoryTransferRuntime owner, object lease)
    {
        if (!ReferenceEquals(owner, driver.StoryTransfers) || !owner.OwnsConsumption(lease) || !RecoverPending()) return false;
        var desk = EmporiumEntry.Instance?.backInvinvElement;
        if (desk == null) return false;
        var sources = new HashSet<UiReference> { desk.ReferenceKey() };
        if (items.Any(CollectionProtection.Contains) || items.Any(item => !CheckStore(item, sources, storyLease: lease)) ||
            !CollectionSaveAdmission.BeforeSave()) return false;
        var complete = false;
        var ran = Run(() =>
        {
            var receipt = new BatchReceipt(this, Array.Empty<PreparedStore>());
            batchCustody = receipt;
            try
            {
                foreach (var item in items)
                {
                    var source = item.parentInventory;
                    var epoch = State.Epoch; var revision = State.Revision;
                    var snapshot = WorkroomItemCodec.Capture(item, out var nodes);
                    if (!State.Ready || State.Epoch != epoch || State.Revision != revision ||
                        !Contains(source, item) || !GeneralHelper.IsItemOwned(item) ||
                        source!.IsRemoveLocked() || !IsStorySource(source, item, sources))
                        throw new InvalidOperationException("剧情原件在捕获期间变化。");
                    var entry = new PreparedStore { Item = item, Source = source,
                        Record = new WorkroomStorageState.Record { Item = snapshot, Place = "cleanup" },
                        Candidate = new WorkroomItemCodec.Candidate { Root = item, Nodes = nodes } };
                    receipt.Items.Add(entry); // Before any record publication.
                    var next = State.Items.Concat(new[] { entry.Record }).ToList();
                    var reserve = receipt.Phase == 0 ? State.PrepareExternalReplacement(next, State.Epoch, State.Revision) :
                        State.PreparePlacementCompletion(next, null, State.Epoch, State.Revision, receipt);
                    if (!PublishBatch(receipt, reserve, 1)) return;
                    if (!receipt.Current || !Contains(source, item) || source.IsRemoveLocked() ||
                        !GeneralHelper.IsItemOwned(item) || !IsStorySource(source, item, sources))
                        throw new InvalidOperationException("剧情原件在发布期间变化。");
                    entry.Attempted = true;
                    var detached = WorkroomTransferProtocol.Detach(() => source.Expel(item),
                        () => Contains(source, item), () => item.parentInventory != null);
                    if (!receipt.Current || detached.State != WorkroomTransferProtocol.DetachState.Detached)
                        throw new InvalidOperationException("剧情原件归属尚未完成。", detached.Failure);
                    WorkroomItemCodec.Destroy(entry.Candidate);
                }
                complete = true;
            }
            finally
            {
                if (!FinishBatchCustody(receipt)) complete = false;
            }
        }, null, lease);
        return ran && complete;
    }

    private bool Store(GameItem item, HashSet<UiReference>? storySources = null,
        WorkroomStorageState.Origin? origin = null, StoreBatch? transfer = null, bool announce = true)
    {
        if (!CheckStore(item, storySources, transfer) || !CollectionSaveAdmission.BeforeStore(item)) return false;
        var stored = false;
        var ran = Run(() =>
        {
            var source = item.parentInventory;
            var epoch = State.Epoch; var revision = State.Revision;
            var snapshot = WorkroomItemCodec.Capture(item, out var nodes);
            if (!State.Ready || State.Epoch != epoch || State.Revision != revision || !Contains(source, item) ||
                !GeneralHelper.IsItemOwned(item) || !AcceptsBoxItem(item.identifier) || source!.IsRemoveLocked() ||
                (storySources == null ? !Sources().Any(root => root.ReferenceKey() == source.ReferenceKey()) :
                    !IsStorySource(source, item, storySources)) ||
                storySources == null && !WorkroomNativeContext.InventoryTransferAllowed())
                throw new InvalidOperationException("捕获期间存档、记录或来源变化。");
            var record = new WorkroomStorageState.Record { Item = snapshot, Place = "cleanup",
                ReturnTo = origin, HasReturnTo = origin != null };
            var candidate = new WorkroomItemCodec.Candidate { Root = item, Nodes = nodes };
            var receipt = new NativePlacementReceipt(this, true, record, candidate, source, null);
            nativePlacement = receipt;
            var next = State.Items.ToList(); next.Add(record);
            if (!PublishNative(receipt, NativeReplacement(receipt, next), 1)) return;
            receipt.Attempted = true;
            var detached = WorkroomTransferProtocol.Detach(() => source.Expel(item),
                () => Contains(source, item), () => item.parentInventory != null);
            if (!receipt.Current || !FinishNative(receipt)) return;
            stored = detached.State == WorkroomTransferProtocol.DetachState.Detached &&
                State.Find(record.Id)?.Place == "box";
        }, transfer);
        if (stored && transfer == null && announce)
            try { NotifyFrom(driver.RoomAudio, "stored"); }
            catch (Exception feedback) { Core.Log?.Warning("物品已收纳，提示未完成：" + feedback.Message); }
        return ran && stored;
    }

    // Deliberately one deterministic source: the active main inventory at the
    // shop, or room records inside. Drag/drop Sources remains its own contract.
    private static GameGridInventory? CurrentInventory()
    {
        var entry = EmporiumEntry.Instance;
        var grid = entry?.invElement;
        var render = grid?.handler;
        if (grid == null || render == null || !UiElements.Alive(render) || !render.gameObject.activeInHierarchy) return null;
        var window = entry?.invWindow;
        return window != null && window.IsVisible() ? grid : null;
    }

    internal void CollectCurrent(bool inRoom, long epoch)
    {
        if (!RecoverPending()) { Notify("recovery"); return; }
        var audio = driver.RoomAudio;
        using var audioBatch = audio?.Batch();
        if (!State.Ready || State.Epoch != epoch || Busy || CandidateCleanupPending ||
            !(driver.CanCollectCurrent(inRoom) == true)) { NotifyFrom(audio, "recovery"); return; }
        var moved = 0; var failed = 0; var skipped = 0;
        if (inRoom)
        {
            Run(() =>
            {
                var room = State.RoomItems.Where(item => item.Item.Count == 1 && AcceptsBoxItem(item.Item.Identifier)).ToArray();
                skipped = State.RoomItems.Count - room.Length;
                if (room.Length == 0) return;
                failed = room.Length;
                var selected = new HashSet<string>(room.Select(item => item.Id), StringComparer.Ordinal);
                var next = State.Items.Select(item => selected.Contains(item.Id) ? WorkroomStorageState.Copy(item, "box", "") : item).ToList();
                var proof = PrepareExternalReplacement(next, epoch, State.Revision);
                try { CommitExternalPublication(proof); }
                catch
                {
                    if (InspectForwardPublication(proof) == Logic.Workroom.CashRepairOutcome.Committed)
                    { moved = room.Length; failed = 0; }
                    throw;
                }
                moved = room.Length; failed = 0;
                State.RefreshExternalPublication();
                BusinessRuntime.Wake();
            });
        }
        else
        {
            var source = CurrentInventory();
            if (source == null) { NotifyFrom(audio, "unavailable"); return; }
            var candidates = new List<GameItem>();
            var seen = new HashSet<UiReference>();
            var children = source.childItems;
            for (var i = 0; i < children.Count; i++)
                if (children[i] != null && seen.Add(children[i].ReferenceKey())) candidates.Add(children[i]);
            try
            {
                // Stable selection is allowed while pressing this command, but
                // its native references must be released before Store destroys
                // any selected wrapper. Never reset an unfinished gesture here.
                var selection = ItemMultiSelectHandler.current;
                if (selection != null)
                {
                    if (selection.Native().state == 3) selection.Native().OnEventReset();
                    if (!WorkroomStorageGroupDragPatch.ResetComplete(selection))
                        throw new InvalidOperationException("一键收集的原版选中引用尚未完整释放。");
                }
            }
            catch (Exception ex)
            {
                Core.Log?.Error("一键收集已停止，物品仍在原库存；原版手势保留恢复：" + ex);
                NotifyFrom(audio, "recovery"); return;
            }
            StartBatch(new StoreBatch { Audio = audio, Items = candidates.ToArray(), Epoch = epoch, Source = source });
            return;
        }
        var pending = State.PendingRecords.Count;
        if (pending == 0 && CandidateCleanupPending) pending = 1;
        NotifyText(Text("collect_result", moved, skipped, failed, pending));
        audio?.Play(pending > 0 ? "warning" : moved > 0 ? "item_store" : "warning");
        Core.Debug($"[工作间一键收纳] source={(inRoom ? "room" : "main")}; moved={moved}; skipped={skipped}; failed={failed}; pending={pending}; records={State.Items.Count}");
    }

    internal sealed class RoomDrop
    {
        internal readonly WorkroomStorageState.Record Record;
        internal readonly string Id;
        internal readonly int X, Y, Count;
        internal readonly WorkroomItemCodec.Snapshot Item;
        private readonly WorkroomStorage storage;
        internal RoomDrop(WorkroomStorageState.Record record)
        { storage = WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("群拖没有库存拥有者。"); Record = record; Id = record.Id; X = record.X; Y = record.Y; Item = record.Item; Count = record.Item.Count; }
        internal bool Unchanged => Record.Id == Id && ReferenceEquals(storage.State.Find(Id), Record) && Record.Place == "room" &&
            Record.X == X && Record.Y == Y && ReferenceEquals(Record.Item, Item) && Item.Count == Count;
    }

    internal sealed class NativeDrop
    {
        internal readonly GameItemElement Item;
        internal readonly GameInventory Home;
        private readonly int count, identity, x, y, orientation;
        private readonly bool flipped;
        private readonly string identifier;
        internal NativeDrop(GameItemElement item, GameInventory home)
        {
            Item = item; Home = home; count = item.unitCount; identity = item.uniqueId; identifier = item.identifier;
            var shape = item.modifiedShape ?? item.shape;
            if (shape == null) throw new InvalidOperationException("群拖物品形状缺失。");
            x = shape.minX; y = shape.minY; orientation = shape.orientation; flipped = shape.flipped;
        }
        internal bool Unchanged
        {
            get
            {
                if (!Contains(Home, Item) || Item.unitCount != count || Item.uniqueId != identity || Item.identifier != identifier)
                    return false;
                var shape = Item.modifiedShape ?? Item.shape;
                return shape != null && shape.minX == x && shape.minY == y && shape.orientation == orientation && shape.flipped == flipped;
            }
        }
    }

    // Native reset has already restored all ghosts and released every original
    // selection/drop reference. Keep that proof and source custody current for
    // each item: native storage callbacks can invalidate the remaining scope.
    internal void StoreShopGroup(IReadOnlyList<NativeDrop> candidates, long epoch, UiReference handlerPointer)
    {
        if (!RecoverPending()) { Notify("recovery"); return; }
        StartBatch(new StoreBatch { Audio = driver.RoomAudio, Items = candidates.Select(value => (GameItem)value.Item).ToArray(),
            Drops = candidates.ToArray(), Epoch = epoch, Handler = handlerPointer });
    }

    private sealed class StoreBatch
    {
        internal RoomAudioRuntime? Audio;
        internal GameItem[] Items = Array.Empty<GameItem>();
        internal NativeDrop[]? Drops;
        internal GameGridInventory? Source;
        internal long Epoch;
        internal UiReference Handler;
        internal int Moved, Skipped, Failed;
        internal object? Handle;
        internal bool Cancelling;
    }
    private StoreBatch? batch;

    private void StartBatch(StoreBatch next)
    {
        if (Busy || !State.Ready || State.Epoch != next.Epoch || CandidateCleanupPending ||
            State.PendingRecords.Count != 0 || !(driver.CanCollectCurrent(false) == true))
        { NotifyFrom(next.Audio, "recovery"); return; }
        batch = next;
        try { next.Handle = ModRuntime.Coroutines.Start(RunBatch(next)); }
        catch (Exception ex)
        {
            if (ReferenceEquals(batch, next)) batch = null;
            Core.Log?.Error("批量收纳未能启动，物品仍在原位：" + ex);
            NotifyFrom(next.Audio, "failed");
        }
    }

    private const int BatchChunkSize = 8;

    private sealed class PreparedStore
    {
        internal GameItem Item = null!;
        internal GameInventory Source = null!;
        internal WorkroomStorageState.Record Record = null!;
        internal WorkroomItemCodec.Candidate Candidate = null!;
        internal NativeDrop? Drop;
        internal bool Accounted, Attempted;
    }

    private bool BatchScopeValid(StoreBatch current)
        => State.Ready && State.Epoch == current.Epoch && !IsBusy(current) && !CandidateCleanupPending &&
            State.PendingRecords.Count == 0 && BatchInputValid(current);

    private bool BatchInputValid(StoreBatch current)
    {
        var selection = ItemMultiSelectHandler.current;
        return ReferenceEquals(batch, current) && !current.Cancelling && (driver.CanCollectCurrent(false) == true) &&
            (current.Source == null || CurrentInventory()?.ReferenceKey() == current.Source.ReferenceKey()) &&
            (current.Drops == null || selection != null && selection.ReferenceKey() == current.Handler) &&
            (selection == null || WorkroomStorageGroupDragPatch.ResetComplete(selection));
    }

    // No yield between publishing intents and resolving native ownership. Each
    // bounded chunk shares its two publications; first-hall originals retain
    // their existing dedicated admission and recovery path.
    private System.Collections.IEnumerator RunBatch(StoreBatch current)
    {
        try
        {
            yield return null;
            var index = 0;
            while (index < current.Items.Length)
            {
                if (!BatchScopeValid(current)) { current.Failed += current.Items.Length - index; break; }
                var before = index;
                var ok = false;
                Run(() => { StoreChunk(current, ref index); ok = true; }, current);
                if (!ok || batchCustody != null)
                {
                    current.Failed = current.Items.Length - current.Moved - current.Skipped;
                    break;
                }
                if (index == before)
                {
                    var item = current.Items[index++];
                    if (Store(item, origin: NativeInventoryAccess.Remember(item), transfer: current)) current.Moved++;
                    else current.Failed++;
                }
                yield return null;
            }
        }
        finally
        {
            if (ReferenceEquals(batch, current))
            {
                if (!current.Cancelling)
                {
                    batch = null;
                    EndCommand();
#if FORMAL_R04
                    driver.CollectionBusiness.StorageBatchReleased(current.Epoch);
#endif
                }
                if (State.Ready && State.Epoch == current.Epoch)
                {
                    if (current.Drops != null) NotifyGroupResult(current.Audio, "shop", current.Moved, current.Skipped, current.Failed);
                    else
                    {
                        var pending = State.PendingRecords.Count;
                        if (pending == 0 && CandidateCleanupPending) pending = 1;
                        NotifyText(Text("collect_result", current.Moved, current.Skipped, current.Failed, pending));
                        current.Audio?.Play(pending > 0 || current.Moved == 0 ? "warning" : "item_store");
                        Core.Debug($"[工作间一键收纳] source=main; moved={current.Moved}; skipped={current.Skipped}; failed={current.Failed}; pending={pending}; records={State.Items.Count}");
                    }
                }

            }
        }
    }

    private void StoreChunk(StoreBatch current, ref int index)
    {
        var prepared = new List<PreparedStore>();
        var stop = Math.Min(current.Items.Length, index + BatchChunkSize);
        // Events may publish before the chunk takes its epoch/revision stamp.
        if (!CollectionSaveAdmission.BeforeSave()) throw new InvalidOperationException("收藏事件尚未完成。");
        for (; index < stop; index++)
        {
            var item = current.Items[index];
            var source = current.Source ?? current.Drops![index].Home;
            var drop = current.Drops?[index];
            if (!Contains(source, item) || drop != null && !drop.Unchanged) { current.Failed++; continue; }
            if (!AcceptsBoxItem(item.identifier) || !GeneralHelper.IsItemOwned(item)) { current.Skipped++; continue; }
            // Store's busy guard is intentional. Leave the chunk lock before
            // calling that path; do not weaken it for reentrant native callbacks.
            if (CollectionProtection.ContainsFirstHall(item)) break;
            if (item.unitCount != 1 || source.IsRemoveLocked() || !Sources().Any(root => root.ReferenceKey() == source.ReferenceKey()))
            { current.Failed++; continue; }
            try
            {
                var snapshot = WorkroomItemCodec.Capture(item, out var nodes);
                if (ItemSnapshotFacts.Get(snapshot).Collections.Length != 0) break;
                prepared.Add(new PreparedStore { Item = item, Source = source, Drop = drop,
                    Record = new WorkroomStorageState.Record { Item = snapshot, Place = "cleanup", ReturnTo = NativeInventoryAccess.Remember(item) },
                    Candidate = new WorkroomItemCodec.Candidate { Root = item, Nodes = nodes } });
            }
            catch (Exception ex)
            { current.Failed++; Core.Log?.Warning("批量捕获失败，物品保留在原库存：" + ex.Message); }
        }
        if (prepared.Count == 0) return;
        if (!State.Ready || State.Epoch != current.Epoch || !BatchInputValid(current) ||
            !WorkroomNativeContext.InventoryTransferAllowed()) throw new InvalidOperationException("批量收纳范围变化。");
        var receipt = new BatchReceipt(this, prepared);
        batchCustody = receipt; // Holds every original candidate before publishing.
        var reservation = State.PrepareExternalReplacement(
            State.Items.Concat(prepared.Select(value => value.Record)).ToList(), State.Epoch, State.Revision);
        if (!PublishBatch(receipt, reservation, 1)) return;
        try
        {
            foreach (var value in prepared)
            {
                var item = value.Item; var source = value.Source;
                if (!BatchInputValid(current) || !State.Ready || State.Epoch != current.Epoch || !Contains(source, item) ||
                    source.IsRemoveLocked() || !GeneralHelper.IsItemOwned(item) ||
                    !driver.CanCollectCurrent(false) || !WorkroomNativeContext.InventoryTransferAllowed() ||
                    !Sources().Any(root => root.ReferenceKey() == source.ReferenceKey()) ||
                    value.Drop != null && !value.Drop.Unchanged ||
                    !WorkroomItemCodec.Equivalent(value.Record.Item, WorkroomItemCodec.Capture(item)))
                { value.Accounted = true; current.Failed++; continue; }
                value.Attempted = true;
                var detached = WorkroomTransferProtocol.Detach(() => source.Expel(item),
                    () => Contains(source, item), () => item.parentInventory != null);
                if (!receipt.Current) throw new InvalidOperationException("批存原会话在原生回调中变化。");
                value.Accounted = true;
                if (detached.State == WorkroomTransferProtocol.DetachState.Detached) current.Moved++;
                else current.Failed++;
            }
        }
        finally
        {
            current.Failed += prepared.Count(value => !value.Accounted);
            if (!FinishBatchCustody(receipt))
                throw new InvalidOperationException("批存原件归属或完成发布尚未明确，保留同一批凭据。");
        }
    }

    private StoreBatch? CancelBatch()
    {
        var previous = batch;
        if (previous?.Handle == null) return null;
        // Stop may run the original enumerator's finally. Keep its handle and
        // owner reachable until both the stop and completion cleanup succeed.
        previous.Cancelling = true;
        ModRuntime.Coroutines.Stop(previous.Handle);
        previous.Handle = null;
        if (!ReferenceEquals(batch, previous)) return null;
        batch = null;
        return previous;
    }

    private void NotifyGroupResult(RoomAudioRuntime? audio, string source, int moved, int skipped, int failed)
    {
        var pending = State.PendingRecords.Count;
        if (pending == 0 && CandidateCleanupPending) pending = 1;
        NotifyText(Text("selected_result", moved, skipped, failed, pending));
        audio?.Play(pending > 0 ? "warning" : moved > 0 ? "item_store" : "warning");
        Core.Debug($"[工作间群拖收纳] source={source}; moved={moved}; skipped={skipped}; failed={failed}; pending={pending}");
    }

    private static bool IsPlaced(GameItem item, GameInventory? target, int count) =>
        count > 0 && item.unitCount == count && Contains(target, item);

    internal static IEnumerable<GameItem> OwnedRoots()
    {
        var items = new Dictionary<UiReference, GameItem>();
        var native = EmporiumEntry.Instance?.GetAllOwnedItems();
        if (native != null) foreach (var item in native)
            if (item != null) items[item.ReferenceKey()] = item;
        // The native owned list need not enumerate PlayerStore.gridInv. Include
        // every supported scene root at this transaction/recovery boundary,
        // including locked roots, so duplicate identities cannot be restored.
        foreach (var pair in NativeInventoryAccess.Inventories(includeLocked: true))
            foreach (var item in pair.Grid.childItems)
                if (item != null && GeneralHelper.IsItemOwned(item)) items[item.ReferenceKey()] = item;
        return items.Values;
    }

    private static HashSet<int> NativeOwnedIds()
    {
        var ids = new HashSet<int>();
        foreach (var item in OwnedRoots())
            if (item != null)
            {
                ids.Add(item.uniqueId);
                if (WorkroomMachineFacts.Read(item) is { } machine)
                    foreach (var id in machine.StoredIdentities) ids.Add(id);
                foreach (var content in WorkroomCrateContents.Read(item))
                    foreach (var id in WorkroomItemCodec.Identities(content)) ids.Add(id);
                foreach (var part in WorkroomComponentParts.ReadComposition(item) ?? new List<WorkroomItemCodec.Snapshot>())
                    foreach (var id in WorkroomItemCodec.Identities(part)) ids.Add(id);
            }
        return ids;
    }

    internal bool Run(Action action) => Run(action, null);

    // Migrated runtimes own their command result and diagnostics. Legacy Run remains until its callers migrate.
    internal bool TryRunCommand(Action action)
    {
        if (Busy) return false;
        busy = true;
        try { action(); return true; }
        finally { EndCommand(); }
    }

    // Only the runtime's current attempt ticket may cross its own barrier.
    // Recovery has no such ticket, and no ordinary caller can bypass Unknown.
    internal bool TryRunPlacementCommand(PlacementRuntime runtime, object lease, Action action)
    {
        if (busy || batch != null || WorkroomDriver.PlacementCommandBlocked(runtime, lease)) return false;
        busy = true;
        try { action(); return true; }
        finally { EndCommand(); }
    }

    internal bool TryRunPartCommand(PartProcessingRuntime runtime, object lease, Action action)
    {
        if (busy || batch != null || WorkroomDriver.PartCommandBlocked(runtime, lease)) return false;
        busy = true;
        try { action(); return true; }
        finally { EndCommand(); }
    }

    internal bool TryRunRecyclingCommand(BatchRecyclingRuntime runtime, object lease, Action action)
    {
        if (busy || batch != null || WorkroomDriver.RecyclingCommandBlocked(runtime, lease)) return false;
        busy = true;
        try { action(); return true; }
        finally { EndCommand(); }
    }

    internal bool TryRunAssemblyCommand(ComponentAssemblyRuntime runtime, object lease, Action action)
    {
        if (busy || batch != null || WorkroomDriver.AssemblyCommandBlocked(runtime, lease)) return false;
        busy = true;
        try { action(); return true; }
        finally { EndCommand(); }
    }

    internal bool TryRunMachineCommand(MachineAssemblyRuntime runtime, object lease, Action action)
    {
        if (busy || batch != null || WorkroomDriver.MachineCommandBlocked(runtime, lease)) return false;
        busy = true;
        try { action(); return true; }
        finally { EndCommand(); }
    }

    internal bool TryRunCollectionRoomCommand(CollectionRoomRuntime runtime, object lease, Action action)
    {
        if (busy || batch != null || HasMaintenanceExceptSave || WorkroomDriver.CollectionRoomCommandBlocked(runtime, lease)) return false;
        busy = true;
        try { action(); return true; }
        finally { EndCommand(); }
    }

    private bool Run(Action action, StoreBatch? transfer, object? storyLease = null)
    {
        if (IsBusy(transfer, storyLease)) return false;
        return RunCore(action, transfer != null ? transfer.Audio : driver.RoomAudio);
    }

#if FORMAL_R04
    // Only this driver's current reward operation may pass its own barrier.
    // The local storage lease covers the first factory, restore and native calls.
    internal bool TryRunCollectionReward(CollectionRewardRuntime runtime, object lease, Action advance)
    {
        if (busy || batch != null || batchCustody != null || State.PendingRecords.Count != 0 ||
            CandidateCleanupPending && !runtime.RecoveringCleanup ||
            !State.Ready || WorkroomDriver.CollectionRewardCommandBlocked(runtime, lease)) return false;
        busy = true;
        try { advance(); return true; }
        finally { EndCommand(); }
    }

    // The server owner acquires its nonce before any native quote or recovery.
    // Only that exact operation may pass its own foreign-transfer barrier.
    internal bool TryRunServerRoom(ServerRoomRuntime runtime, object lease, Action action)
    {
        if (busy || batch != null || HasMaintenanceExceptSave || !State.Ready ||
            WorkroomDriver.ServerRoomCommandBlocked(runtime, lease)) return false;
        busy = true;
        try { action(); return true; }
        finally { EndCommand(); }
    }

    // One source operation owns this lease from its first native quote/factory
    // through publication. Its exact nonce may cross only its own source barrier.
    internal bool TryRunCollectionBusiness(CollectionBusinessRuntime runtime, object lease, Action action)
    {
        if (busy || batch != null || HasMaintenanceExceptSave || !State.Ready ||
            WorkroomDriver.CollectionBusinessCommandBlocked(runtime, lease)) return false;
        busy = true;
        try { action(); return true; }
        finally { EndCommand(); }
    }
#endif

    private void EndCommand()
    {
        busy = false;
        if (batch != null || nativePlacement == null && batchCustody == null && !CandidateCleanupPending) return;
        try { RecoverPending(); }
        catch (Exception error)
        {
            Core.Log?.Error("结束失败物品交接时无法更新储物记录：" + error);
            Notify("failed");
        }
    }

    private bool RunCore(Action action, RoomAudioRuntime? audio)
    {
        using var performance = PerformanceTrace.Begin(PerformanceTrace.Part.StorageRun, true);
        var timer = Stopwatch.StartNew();
        busy = true;
        try { action(); return true; }
        catch (Exception ex)
        { Core.Log?.Error("工作间储物操作失败，本次交接结束：" + ex); NotifyFrom(audio, "failed"); return false; }
        finally
        {
            EndCommand();

            if (timer.ElapsedMilliseconds >= 12 && NativeGameAccess.Clock - lastSlowLog >= 5000)
            {
                lastSlowLog = NativeGameAccess.Clock;
                Core.Debug($"[工作间储物耗时] action={action.Method.Name}; elapsedMs={timer.ElapsedMilliseconds}; records={State.Items.Count}; revision={State.Revision}");
            }
        }
    }

}
