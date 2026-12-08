using System;
using System.Collections.Generic;
using System.Linq;
namespace PCExpansion;

// Keep an original story ticket for an explicit player retry. Only synchronous
// transfer execution excludes unrelated work; a retained ticket is not a save barrier.
internal sealed class StoryTransferRuntime
{
    private readonly WorkroomDriver driver;
    internal StoryTransferRuntime(WorkroomDriver driver) { this.driver = driver; }

    private sealed class Ticket
    {
        internal UiReference Owner;
        internal string Run = "";
        internal int Slot;
        internal bool Consume, Removed, PhysicalGrantCompleted, RollingBack;
        internal WorkroomItemCodec.Snapshot[] Batch = Array.Empty<WorkroomItemCodec.Snapshot>();
        internal Action Committed = null!;
        internal Action? RolledBack;
        internal (int X, int Y, int Orientation)? FixedPlacement;
        internal readonly List<WorkroomItemCodec.Candidate> Candidates = new();
        internal readonly List<WorkroomItemCodec.Snapshot> GrantBaselines = new();
    }
    private Ticket? pending;
    private bool executing;
    internal bool Pending => pending != null || executing;
    internal bool InProgress => executing;
    internal bool BeforeSave() => !executing;

    private string Text(string key) => LanguageText.Get("luoxi.transfer." + key);
    private bool Same(Ticket t) => ReferenceEquals(WorkroomDriver.Current, driver) && PlayerStore.IsInstanceExist() && PlayerStore.Instance != null &&
        PlayerStore.Instance.ReferenceKey() == t.Owner && PlayerStore.Instance.runID == t.Run &&
        PlayerStore.Instance.saveSlotId == t.Slot && driver.Storage.State.SameOwner();
    private int Id(WorkroomItemCodec.Snapshot s) => s.Nodes[0].UniqueId;
    private Ticket Create(IReadOnlyList<WorkroomItemCodec.Snapshot> batch, Action committed, bool consume)
    {
        var store = WorkroomNativeContext.ExistingStore() ?? throw new InvalidOperationException("店铺不可用。");
        if (!driver.Storage.State.Ready || batch.Count is < 1 or > 6 || committed == null)
            throw new InvalidOperationException("剧情交接尚未就绪。");
        var identities = new HashSet<int>();
        foreach (var item in batch)
        {
            WorkroomItemCodec.Validate(item);
            if (item.Count != 1 || !item.Footprint.Cells.All(cell => cell != 0) ||
                WorkroomItemCodec.Identities(item).Any(id => !identities.Add(id)))
                throw new InvalidOperationException("剧情货单身份或形状无效。");
        }
        return new Ticket { Owner = store.ReferenceKey(), Run = store.runID, Slot = store.saveSlotId,
            Batch = batch.ToArray(), Committed = committed, Consume = consume };
    }

    private bool Available => ReferenceEquals(WorkroomDriver.Current, driver) && !Pending && driver.Storage.State.Ready && !driver.Storage.Busy &&
        driver.Storage.State.PendingRecords.Count == 0 && !driver.Storage.CandidateCleanupPending &&
        !driver.NpcCommerce.Pending;

    private static GameGridInventory? Desk => EmporiumEntry.Instance?.backInvinvElement;
    internal bool OwnsConsumption(object? lease) => executing && pending is { Consume: true } value &&
        ReferenceEquals(lease, value) && Same(value);
    internal bool NeedsGrantRetry => !executing && pending is { Consume: false } value && Same(value);
    internal bool RetryPendingGrant(out string reason)
    {
        reason = Text("busy");
        if (NeedsGrantRetry && pending!.RollingBack)
        {
            RetryRecovery();
            // A rollback never completes delivery, including when its own cleanup fails.
            reason = LanguageText.Get("workroom.storage.failed");
            return false;
        }
        return NeedsGrantRetry && TryGrantStoryBatch(pending!.Batch, pending.Committed, out reason);
    }

    internal bool CanFitDeskBatch(IReadOnlyList<WorkroomItemCodec.Snapshot> batch)
        => TryPlanDeskBatch(batch, out _, out _);

    internal bool TryPlanDeskBatch(IReadOnlyList<WorkroomItemCodec.Snapshot> batch,
        out BatchPacking.Placement[] placements, out (int X, int Y)[] origins)
    {
        placements = Array.Empty<BatchPacking.Placement>(); origins = Array.Empty<(int, int)>();
        var desk = Desk;
        return !Pending && driver.Storage.State.Ready && driver.Storage.State.SameOwner() &&
            WorkroomNativeContext.InventoryTransferAllowed() && desk != null && !desk.IsInsertLocked() &&
            GeneralHelper.MayPlayerInsertInto(desk) &&
            (batch.Count == 0 || NativeInventoryAccess.TryPlanBatch(new[] { desk }, batch, out placements, out origins));
    }

    // Requirements describe the goods, never their former owner or internal IDs.
    // Selection captures only independent, owned objects on the shop desk.
    internal bool TrySelectDeskBatch(IReadOnlyList<WorkroomItemCodec.Snapshot> requirements,
        out IReadOnlyList<WorkroomItemCodec.Snapshot> selected, out IReadOnlyList<string> missing,
        bool matchCondition = true, Func<WorkroomItemCodec.Snapshot, bool>? eligible = null, object? queryLease = null)
    {
        var result = new List<WorkroomItemCodec.Snapshot>(); var gaps = new List<string>();
        var used = new HashSet<int>();
        foreach (var expected in requirements)
        {
            var found = SelectDeskItem(item => Core.Clean(item.identifier) == expected.Identifier ||
                    !matchCondition && PCExpansion.Logic.Collection.CollectionQuestRules.Model(Core.Clean(item.identifier)) ==
                    PCExpansion.Logic.Collection.CollectionQuestRules.Model(expected.Identifier),
                snapshot => !used.Contains(Id(snapshot)) && snapshot.Count == expected.Count &&
                    (!matchCondition || PCExpansion.Logic.Npc.LuoxiStoryRules.MatchesGoods(expected.Identifier,
                        expected.Count, !WorkroomComponentAssembly.Intact(expected), snapshot.Identifier, snapshot.Count,
                        !WorkroomComponentAssembly.Intact(snapshot), snapshot.Nodes.Any(node => node.Machine != null))) &&
                    (eligible == null || eligible(snapshot)), queryLease);
            if (found == null) gaps.Add(expected.DisplayName);
            else { used.Add(Id(found)); result.Add(found); }
        }
        selected = result; missing = gaps; return gaps.Count == 0;
    }

    internal bool TrySelectDeskItem(Func<WorkroomItemCodec.Snapshot, bool> predicate,
        out WorkroomItemCodec.Snapshot? selected, object? queryLease = null)
    {
        selected = SelectDeskItem(_ => true, predicate, queryLease); return selected != null;
    }

    private WorkroomItemCodec.Snapshot? SelectDeskItem(Func<GameItem, bool> filter,
        Func<WorkroomItemCodec.Snapshot, bool> predicate, object? queryLease)
    {
        var desk = Desk;
        var state = driver.Storage.State;
        if (Pending || !state.Ready || !state.SameOwner() || driver.NpcCommerce.Pending ||
            driver.Storage.Busy && (queryLease == null || !driver.CollectionBusiness.OwnsOperation(queryLease)) ||
            !WorkroomNativeContext.InventoryTransferAllowed() || desk == null || desk.IsRemoveLocked()) return null;
        var epoch = state.Epoch; var revision = state.Revision;
        foreach (var item in desk.childItems)
        {
            if (item == null || item.unitCount != 1 || !filter(item) || !WorkroomStorage.Contains(desk, item) ||
                !GeneralHelper.IsItemOwned(item) || CollectionProtection.Contains(item)) continue;
            var snapshot = WorkroomItemCodec.Capture(item);
            WorkroomItemCodec.Validate(snapshot);
            if (!state.SameOwner() || state.Epoch != epoch || state.Revision != revision ||
                Desk?.ReferenceKey() != desk.ReferenceKey()) throw new InvalidOperationException("台面选物期间会话或库存变化。");
            if (predicate(snapshot) && WorkroomStorage.Contains(desk, item) && GeneralHelper.IsItemOwned(item)) return snapshot;
        }
        return null;
    }

    internal bool TryGrantStoryBatch(IReadOnlyList<WorkroomItemCodec.Snapshot> batch,
        Action committed, out string reason)
        => GrantBatch(batch, committed, out reason, out _);

    internal bool TryGrantQuestBatch(IReadOnlyList<WorkroomItemCodec.Snapshot> batch,
        Action committed, Action rolledBack, out string reason)
        => GrantBatch(batch, committed, out reason, out _, rolledBack);

    internal bool TryGrantStoryItemAt(WorkroomItemCodec.Snapshot item, Action committed,
        int x, int y, int orientation, out string reason)
        => GrantBatch(new[] { item }, committed, out reason, out _, fixedPlacement: (x, y, orientation));

    internal bool GrantBatch(IReadOnlyList<WorkroomItemCodec.Snapshot> batch, Action committed,
        out string reason, out bool waitingForSpace, Action? rolledBack = null,
        (int X, int Y, int Orientation)? fixedPlacement = null)
    {
        waitingForSpace = false;
        reason = Text("busy");
        if (!executing && pending is { Consume: false } retry && Same(retry) &&
            batch.Select(Id).SequenceEqual(retry.Batch.Select(Id)))
        {
            if (retry.RollingBack) { RetryRecovery(); return false; }
            executing = true;
            try { return PlaceGrant(retry, out reason, out _); }
            catch (Exception ex)
            {
                if (!retry.PhysicalGrantCompleted) retry.RollingBack = true;
                reason = Text("busy");
                Core.Log?.Error("剧情台面交付等待恢复：" + ex); return false;
            }
            finally { executing = false; }
        }
        if (!Available) return false;
#if FORMAL_DIAGNOSTICS
        using var timing = new FeedbackDiagnostics.Operation("LuoxiGrant");
#endif
        executing = true;
        Ticket? value = null;
        try
        {
            value = Create(batch, committed, false);
            value.RolledBack = rolledBack; value.FixedPlacement = fixedPlacement;
            // Never restore an ID which exists, even nested in another machine.
            var existingIds = AllOwnedIdentities();
#if FORMAL_DIAGNOSTICS
            timing.Mark("validate-and-identities");
#endif
            if (batch.SelectMany(WorkroomItemCodec.Identities).Any(existingIds.Contains))
            { reason = Text("identity_conflict"); return false; }
            foreach (var item in batch)
            {
                var candidate = WorkroomItemCodec.Restore(item);
                value.Candidates.Add(candidate);
                GeneralHelper.SetItemOwned(candidate.Root, true);
                value.GrantBaselines.Add(WorkroomItemCodec.Capture(candidate.Root));
            }
#if FORMAL_DIAGNOSTICS
            timing.Mark("restore");
#endif
            var received = PlaceGrant(value, out reason, out waitingForSpace);
#if FORMAL_DIAGNOSTICS
            timing.Mark("accept-and-commit");
#endif
            return received;
        }
        catch (Exception ex)
        {
            if (value != null && ReferenceEquals(pending, value) && !value.PhysicalGrantCompleted) value.RollingBack = true;
            waitingForSpace = false;
            Core.Log?.Error("洛夕整批交付等待恢复：" + ex);
            reason = Text("busy"); return false;
        }
        finally
        {
            if (value != null && !ReferenceEquals(pending, value))
                foreach (var c in value.Candidates)
                    if (!c.Cleaned && c.Root.parentInventory == null)
                        try { WorkroomItemCodec.Destroy(c); } catch (Exception ex) { Core.Log?.Warning(ex.Message); }
            // Only a rejected placement with every temporary original retired can be offered again.
            if (waitingForSpace && value!.Candidates.Any(candidate => !candidate.Cleaned))
            {
                waitingForSpace = false;
                reason = Text("busy");
            }
            executing = false;
        }
    }

    internal bool TryConsumeStoryBatch(IReadOnlyList<WorkroomItemCodec.Snapshot> batch,
        Action committed, out IReadOnlyList<string> missing)
    {
        missing = new[] { Text("busy") };
        if (!Available || batch.Any(CollectionProtection.Contains)) return false;
#if FORMAL_DIAGNOSTICS
        using var timing = new FeedbackDiagnostics.Operation("LuoxiConsume");
#endif
        executing = true;
        try
        {
            var value = Create(batch, committed, true);
            var sources = Find(batch, out missing, false);
#if FORMAL_DIAGNOSTICS
            timing.Mark("validate-originals");
#endif
            if (missing.Count != 0) return false;
            // The full batch was checked before any move. A failed attempt is
            // not retained for replay after unrelated inventory changes.
            pending = value;
            RecoverConsume(value);
#if FORMAL_DIAGNOSTICS
            timing.Mark("consume-and-commit");
#endif
            missing = Array.Empty<string>(); return pending == null;
        }
        catch (Exception ex)
        { Core.Log?.Error("剧情整批归还失败，本次操作结束：" + ex); missing = new[] { Text("busy") }; return false; }
        finally { pending = null; executing = false; }
    }

    private sealed class Source
    {
        internal GameItem? Native;
        internal WorkroomStorageState.Record? Record;
        internal WorkroomItemCodec.Snapshot Item = null!;
        internal bool Exact = true;
    }
    private List<Source> Find(IReadOnlyList<WorkroomItemCodec.Snapshot> batch,
        out IReadOnlyList<string> missing, bool includeCustody = true)
    {
        var requested = batch.ToDictionary(Id);
        var all = new List<Source>(); var seen = new HashSet<UiReference>();
        var grid = Desk;
        if (grid != null && !grid.IsRemoveLocked()) foreach (var item in grid.childItems)
            if (item != null && requested.TryGetValue(item.uniqueId, out var expected) && seen.Add(item.ReferenceKey()) &&
                WorkroomStorage.Contains(grid, item) && GeneralHelper.IsItemOwned(item))
                all.Add(new Source { Native = item, Item = expected,
                    Exact = WorkroomItemCodec.Equivalent(expected, WorkroomItemCodec.Capture(item)) });
        if (includeCustody) foreach (var record in driver.Storage.State.Items)
            if (record.Place is "box" or "room" && requested.ContainsKey(Id(record.Item)))
                all.Add(new Source { Record = record, Item = record.Item });
        var selected = new List<Source>(); var gaps = new List<string>();
        foreach (var expected in batch)
        {
            var hits = all.Where(s => Id(s.Item) == Id(expected)).ToArray();
            if (hits.Length != 1 || !hits[0].Exact ||
                hits[0].Native == null && !WorkroomItemCodec.Equivalent(expected, hits[0].Item)) gaps.Add(expected.DisplayName);
            else selected.Add(hits[0]);
        }
        missing = gaps; return selected;
    }

    private HashSet<int> AllOwnedIdentities()
    {
        var found = StoryItemIdentity.Owned();
        foreach (var item in driver.Storage.State.Items) found.UnionWith(WorkroomItemCodec.Identities(item.Item));
        return found;
    }

    private void RecoverConsume(Ticket value)
    {
        if (!Same(value) || value.Batch.Any(CollectionProtection.Contains)) throw new InvalidOperationException("归还会话或消耗资格不一致。");
        var sources = Find(value.Batch, out var missing);
        if (missing.Count != 0) throw new InvalidOperationException("归还保管凭据不完整。");
        if (sources.Any(source => source.Native != null))
        {
            if (!driver.Storage.StoreStoryBatch(sources.Where(source => source.Native != null).Select(source => source.Native!).ToArray(), this, value)) return;
            sources = Find(value.Batch, out missing);
        }
        if (missing.Count != 0 || sources.Any(source => source.Record == null))
            throw new InvalidOperationException("归还保管凭据不完整。");
        var ids = sources.Select(source => source.Record!.Id).ToHashSet();
        // Use only the current document. Never retain a complete replacement
        // across a failed operation, which could overwrite later independent work.
        driver.Storage.State.Replace(driver.Storage.State.Items.Where(source => !ids.Contains(source.Id)).ToList());
        value.Removed = true;
        Finish(value);
    }

    private void RecoverGrant(Ticket value)
    {
        if (!Same(value)) throw new InvalidOperationException("交付恢复会话不一致。");
        if (value.RollingBack) { RollBackGrant(value); return; }
        // Recovery may acknowledge an already completed native accept, but it
        // never looks for space or delivers another item without a player click.
        var desk = Desk;
        if (desk == null || value.Candidates.Any(candidate => candidate.Cleaned ||
            !WorkroomStorage.Contains(desk, candidate.Root) || !GeneralHelper.IsItemOwned(candidate.Root))) return;
        value.PhysicalGrantCompleted = true;
        Finish(value);
    }

    private void RollBackGrant(Ticket value)
    {
        // Only an interrupted real native grant reaches this path. Reclaim the
        // same physical candidates; ordinary full-desk preflights never create it.
        for (var i = 0; i < value.Candidates.Count; i++)
        {
            var candidate = value.Candidates[i];
            if (candidate.Cleaned) continue;
            if (!Same(value)) throw new InvalidOperationException("台面回收期间会话变化。");
            var root = candidate.Root; var baseline = value.GrantBaselines[i];
            var actual = WorkroomItemCodec.Reorient(WorkroomItemCodec.Capture(root), baseline.Orientation);
            if (!WorkroomItemCodec.Equivalent(baseline, actual))
                throw new InvalidOperationException("台面回调改变了货物内容，保留原票据等待核对。");
            if (root.parentInventory != null)
            {
                var desk = Desk;
                if (desk == null || !WorkroomStorage.Contains(desk, root) || !GeneralHelper.IsItemOwned(root))
                    throw new InvalidOperationException("台面回收归属未知，保留原票据。");
                var detached = WorkroomTransferProtocol.Detach(() => desk.Expel(root),
                    () => desk.childItems.Any(item => item != null && item.ReferenceKey() == root.ReferenceKey()),
                    () => root.parentInventory != null);
                if (!Same(value) || detached.State != WorkroomTransferProtocol.DetachState.Detached)
                    throw new InvalidOperationException("台面回收尚未确认。", detached.Failure);
                actual = WorkroomItemCodec.Reorient(WorkroomItemCodec.Capture(root), baseline.Orientation);
                if (!Same(value) || !WorkroomItemCodec.Equivalent(baseline, actual))
                    throw new InvalidOperationException("台面移出回调改变了货物内容，保留原票据等待核对。");
            }
            if (root.parentInventory != null ||
                Desk?.childItems.Any(item => item != null && item.ReferenceKey() == root.ReferenceKey()) == true ||
                WorkroomStorage.OwnedRoots().Any(item => item.ReferenceKey() == root.ReferenceKey()))
                throw new InvalidOperationException("台面回收物仍被库存索引，保留原票据。");
            WorkroomItemCodec.Destroy(candidate);
        }
        if (!Same(value) || !ReferenceEquals(pending, value)) throw new InvalidOperationException("台面回收票据变化。");
        value.RolledBack?.Invoke();
        if (!Same(value) || !ReferenceEquals(pending, value)) throw new InvalidOperationException("台面回收来源票据变化。");
        pending = null;
        BusinessRuntime.Wake();
    }

    private bool PlaceGrant(Ticket value, out string reason, out bool waitingForSpace)
    {
        waitingForSpace = false;
        reason = Text("busy");
        var desk = Desk;
        if (!Same(value) || !WorkroomNativeContext.InventoryTransferAllowed() || desk == null ||
            desk.IsInsertLocked() || !GeneralHelper.MayPlayerInsertInto(desk)) return false;
        var remaining = value.Candidates.Where(candidate => candidate.Root.parentInventory == null).ToArray();
        if (value.Candidates.Any(candidate => candidate.Root.parentInventory != null &&
            (!WorkroomStorage.Contains(desk, candidate.Root) || !GeneralHelper.IsItemOwned(candidate.Root))))
            throw new InvalidOperationException("交付物离开原台面，禁止推测完成或重建。");
        var batch = remaining.Select(candidate => value.Batch.Single(snapshot => Id(snapshot) == candidate.Root.uniqueId)).ToArray();
        if (remaining.Length != 0)
        {
            BatchPacking.Placement[] placements = Array.Empty<BatchPacking.Placement>();
            (int X, int Y)[] origins = Array.Empty<(int, int)>();
            if (!value.FixedPlacement.HasValue &&
                !NativeInventoryAccess.TryPlanBatch(new[] { desk }, batch, out placements, out origins))
            {
                waitingForSpace = true;
                reason = Text("counter_full");
                return false;
            }
            if (value.FixedPlacement.HasValue && remaining.Length != 1) throw new InvalidOperationException("固定台面落点只接受单件货物。");
            var markers = new List<SlotMarker>();
            for (var i = 0; i < remaining.Length; i++)
            {
                var root = remaining[i].Root; var shape = root.modifiedShape ?? root.shape;
                var spot = value.FixedPlacement ?? (origins[0].X + placements[i].X,
                    origins[0].Y + placements[i].Y, (shape.orientation + (placements[i].Rotated ? 1 : 0)) % 4);
                var proposed = new GridShapeBuilder(shape).SetOrientation(spot.Item3).SetPosition(spot.Item1, spot.Item2).Build();
                if (!desk.CheckInventorySlotStillValid(root, proposed, root.modifiedState) ||
                    !GeneralHelper.MayOwnershipAcceptItem(root, desk)) return false;
                markers.Add(new SlotMarker { item = root, inventory = desk, itemGridShape = proposed, numTransfer = 1 });
            }
            pending = value;
            foreach (var marker in markers)
            {
                if (!Same(value) || Desk?.ReferenceKey() != desk.ReferenceKey() ||
                    !desk.CheckInventorySlotStillValid(marker.item, marker.itemGridShape, marker.item.modifiedState))
                    throw new InvalidOperationException("整批台面交付期间会话或位置变化。");
                try { marker.AcceptUnchecked(); }
                catch (Exception ex) { Core.Log?.Warning("剧情交付回调异常，回读实际归属：" + ex.Message); }
                if (!WorkroomStorage.Contains(desk, marker.item) || !GeneralHelper.IsItemOwned(marker.item))
                    throw new InvalidOperationException("剧情台面交付尚未确认。");
            }
        }
        RecoverGrant(value);
        if (pending != null) return false;
        reason = ""; return true;
    }

    private void Finish(Ticket value)
    {
        if (!Same(value) || !ReferenceEquals(value, pending)) throw new InvalidOperationException("剧情结算会话或原票据变化。");
        value.Committed();
        if (!ReferenceEquals(value, pending)) throw new InvalidOperationException("剧情交接被重入改变。");
        pending = null;
        BusinessRuntime.Wake();
    }
    internal void RetryRecovery()
    {
        if (pending == null || executing) return;
        executing = true;
        try { RecoverGrant(pending); }
        catch (Exception ex) { Core.Log?.Warning("洛夕交接恢复未能完成，保留待处理票据：" + ex); }
        finally { executing = false; }
    }

    internal void PrepareRelease() => SessionLeaving();

    internal void SessionLeaving() { pending = null; }
}
