using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

internal enum ServerRoomOutcome { Refused, Stale, Committed, Failed, Unknown }

// One driver owns the live document and original cash/storage observations.
// Module text is an ordinary synchronous dictionary publication, never a
// second before/after transaction platform.
internal sealed partial class ServerRoomRuntime
{
    internal sealed class PreparedChange
    {
        internal readonly ServerRoomState.Change Change;
        internal readonly IReadOnlyList<WorkroomStorageState.Record>? Records;
        internal readonly int? ExpectedCashBefore;
        internal PreparedChange(ServerRoomState.Change change, IReadOnlyList<WorkroomStorageState.Record>? records = null,
            int? expectedCashBefore = null)
        { Change = change; Records = records; ExpectedCashBefore = expectedCashBefore; }
    }
    private sealed class Operation
    {
        internal readonly ServerRoomContext Context;
        internal readonly ServerRoomState.Document Source, After;
        internal readonly string AfterRaw;
        internal readonly int CashBefore, CashAfter, Delta;
        internal readonly WorkroomStorageState.Document StorageBefore;
        internal readonly FormalStoragePublication? Proof;
        internal readonly ServerRoomDisplay.Snapshot Display;
        internal bool CashAttempted, CashApplied;
        internal Operation(ServerRoomContext context, ServerRoomState.Document source, ServerRoomState.Document after,
            string afterRaw, int cashBefore, int delta,
            WorkroomStorageState.Document storageBefore, FormalStoragePublication? proof, ServerRoomDisplay.Snapshot display)
        {
            Context = context; Source = source; After = after;
            AfterRaw = afterRaw; CashBefore = cashBefore; Delta = delta;
            CashAfter = checked(cashBefore + delta); StorageBefore = storageBefore; Proof = proof; Display = display;
        }
    }
    private readonly ServerRoomAdapter adapter;
    private ServerRoomContext? bound;
    private ServerRoomState.Document? document;
    private string? moduleRaw, error;
    private bool modulePresent, attached, executing, validating;
    private long checkedStorageRevision = -1;
    private object? operationLease;
    private Func<bool>? preparationCurrent;
    private Func<bool> NativePreparation => preparationCurrent ??
        throw new InvalidOperationException("机架原生操作必须属于当前准备阶段。");
    private Operation? operation;
    private ServerRoomDisplay.Snapshot display = ServerRoomDisplay.Empty();
    internal event Action? Changed;
    internal ServerRoomRuntime(WorkroomDriver driver) { adapter = new ServerRoomAdapter(driver); }
    // Trusted internal read. Published documents are immutable; builders use Advance.
    internal ServerRoomState.Document? Current => document;
    internal ServerRoomDisplay.Snapshot Display => display;
    internal string? Error => error ?? nightError;
    internal ServerRoomOutcome LastOutcome { get; private set; }
    internal Exception? LastFailure { get; private set; }
    internal bool AssetPending => executing || operation != null;
    internal bool NightPending => night != null || sleepRequested;
    internal bool AllowCommands => adapter.Enabled && !AssetPending && !NightPending && error == null && nightError == null;
    internal bool AllowSave => true;
    internal bool Ready => adapter.Enabled && OriginalContextReady;
    internal bool OriginalContextReady => document != null && error == null && OwnerCurrent() &&
        adapter.Storage.Ready && checkedStorageRevision == adapter.Storage.Revision && operation == null;
    internal bool RecoveringOriginal { get; private set; }
    internal bool OwnsOperation(object lease) => executing && ReferenceEquals(operationLease, lease);
    private bool OwnerCurrent() => bound != null && adapter.IsCurrent(bound);
    internal bool Owns(PlayerStore owner) => bound != null && ReferenceEquals(bound.Owner, owner) && OwnerCurrent();
    internal CollectionBenefits.Snapshot Benefits => adapter.Benefits;
    internal string CollectionLeaseSource => adapter.LeaseSource(Benefits);
    internal IReadOnlyList<ServerRoomEconomy.MachineFact> MachineFacts(ServerRoomState.Document value) => adapter.Machines(value);
    internal ServerRoomEconomy.MachineFact MachineFact(ServerRoomState.Document value, string id) => adapter.Machine(value, id);

    internal void Attach()
    {
        if (attached) return;
        attached = true; adapter.Storage.Changed += StorageChanged;
    }
    private void StorageChanged()
    { if (bound != null && OwnerCurrent()) WorldChanged(bound.Owner); }
    internal void SessionReady(PlayerStore owner)
    {
        if (bound != null)
        {
            if (!ReferenceEquals(bound.Owner, owner) || !OwnerCurrent())
                throw new InvalidOperationException("机房原会话尚未结束。");
            WorldChanged(owner); return;
        }
        bound = adapter.ReadContext(owner);
        try
        {
            var input = adapter.Read(bound); modulePresent = input.Present; moduleRaw = input.Raw;
            if (!modulePresent && owner.modData != null && owner.modData.ContainsKey("pcexpansion.server-room.v1"))
                throw new InvalidOperationException("检测到旧机房记录，保留原文。");
            document = ServerRoomStateCodec.Load(input.Present, input.Raw, bound.Run, bound.Slot) ??
                ServerRoomState.New(bound.Run, bound.Slot);
            adapter.ValidateRacks(document); checkedStorageRevision = adapter.Storage.Revision;
        }
        catch (Exception failure)
        { error = "data_error"; display = ServerRoomDisplay.Empty(error); adapter.Report("load", failure); }
        RefreshDisplay(); Notify();
        InitializeMarket();
    }
    private bool MatchesRaw()
    {
        var actual = adapter.Read(bound!);
        return actual.Present == modulePresent && string.Equals(actual.Raw, moduleRaw, StringComparison.Ordinal);
    }
    private void RequireSource(ServerRoomState.Document source)
    {
        if (!OwnerCurrent() || error != null || !ReferenceEquals(document, source) || !MatchesRaw())
            throw new InvalidOperationException("机房会话、来源或原文已变化。");
        if (!adapter.Storage.Ready) throw new InvalidOperationException("工作间保管尚未就绪。");
        if (checkedStorageRevision != adapter.Storage.Revision)
        { adapter.ValidateRacks(source); checkedStorageRevision = adapter.Storage.Revision; }
    }
    internal bool ValidateCurrent()
    {
        if (validating || executing || operation != null || !OwnerCurrent() || document == null || error != null) return false;
        validating = true;
        try { RequireSource(document); return true; }
        catch (Exception failure)
        { error = "data_error"; display = ServerRoomDisplay.Empty(error); Notify(); adapter.Report("validate", failure); return false; }
        finally { validating = false; }
    }
    private bool Run(Func<ServerRoomState.Document, PreparedChange?> prepare, bool playerCommand)
    {
        if (executing || validating || !adapter.Enabled && (playerCommand || !RecoveringOriginal)) return false;
        LastFailure = null; LastOutcome = ServerRoomOutcome.Refused;
        if (operation != null || !OwnerCurrent() || document == null ||
            error != null || playerCommand && (!AllowCommands || !document.Market.Initialized)) return false;
        executing = true; operationLease = new object(); LastOutcome = ServerRoomOutcome.Refused;
        try
        {
            if (playerCommand && !adapter.CommandsAllowed) return false;
            adapter.TryRun(operationLease, () =>
            {
                var context = bound!; var source = document!;
                RequireSource(source);
                // Capture before prepare: it can Restore/Refresh/Capture native
                // items. This immutable graph owns all original source records.
                var storageBefore = context.Writer.ManagedView();
                preparationCurrent = () => ReferenceEquals(bound, context) && adapter.IsCurrent(context) &&
                    ReferenceEquals(document, source) && ReferenceEquals(context.Writer.ManagedView(), storageBefore);
                var prepared = prepare(source);
                if (!preparationCurrent()) { LastOutcome = ServerRoomOutcome.Stale; return; }
                if (prepared == null) return;
                RequireSource(source);
                Commit(prepared);
            });
        }
        catch (Exception failure)
        {
            LastFailure ??= failure;
            if (LastOutcome != ServerRoomOutcome.Committed)
                LastOutcome = operation != null ? ServerRoomOutcome.Unknown : ServerRoomOutcome.Failed;
            adapter.Report("command", failure);
        }
        finally { operation = null; preparationCurrent = null; operationLease = null; executing = false; }
        return LastOutcome == ServerRoomOutcome.Committed;
    }
    private void Commit(PreparedChange prepared)
    {
        var change = prepared.Change;
        if (!change.Changed) { LastOutcome = ServerRoomOutcome.Committed; return; }
        var context = bound!; var source = document!;
        if (change.Next.Revision != checked(source.Revision + 1))
            throw new InvalidOperationException("机房候选必须前进一个版本。");
        var encoded = ServerRoomStateCodec.Serialize(change.Next);
        var nextDisplay = BuildDisplay(change.Next);
        var storageBefore = context.Writer.ManagedView();
        var proof = prepared.Records == null ? null : adapter.PrepareStorage(context, change.Next, prepared.Records);
        if (proof == null) adapter.ValidateRacks(change.Next);
        RequireSource(source);
        if (!ReferenceEquals(context.Writer.ManagedView(), storageBefore))
            throw new InvalidOperationException("准备期间保管图已变化。");
        var beforeCash = adapter.Cash(context);
        if (prepared.ExpectedCashBefore.HasValue && beforeCash != prepared.ExpectedCashBefore.Value)
            throw new InvalidOperationException("冻结日结提交前现金已变化：现金=" + beforeCash +
                "（预期" + prepared.ExpectedCashBefore.Value + "）。");
        var expected = checked(beforeCash + change.CashDelta);
        if (change.CashDelta < 0 && expected < 0)
        { LastFailure = new InvalidOperationException(LanguageText.Get("production.reason.missing_cash")); LastOutcome = ServerRoomOutcome.Refused; return; }
        var next = new Operation(context, source, change.Next, encoded,
            beforeCash, change.CashDelta, storageBefore, proof, nextDisplay);
        operation = next; // Reachable before the first native money callback.
        ResolveOperation(next);
    }
    private void ResolveOperation(Operation original)
    {
        if (!ReferenceEquals(operation, original) || !adapter.IsCurrent(original.Context)) return;
        var context = original.Context;
        if (!ReferenceEquals(document, original.Source) || !MatchesRaw())
        { LastOutcome = ServerRoomOutcome.Unknown; return; }
        if (!original.CashApplied)
        {
            if (original.CashAttempted) { LastOutcome = ServerRoomOutcome.Unknown; return; }
            original.CashAttempted = true;
            // The audited native calls only subtract/add once. A thrown call
            // retains this exact attempted operation and is never replayed.
            adapter.ChangeCash(context, original.Delta);
            original.CashApplied = true;
        }
        // Native cash callbacks can change the session. Recheck before publishing
        // both prepared documents, with no storage listener between the two writes.
        adapter.RequireCurrent(context);
        if (!MatchesRaw() || !ReferenceEquals(context.Writer.ManagedView(), original.StorageBefore))
        { LastOutcome = ServerRoomOutcome.Unknown; return; }
        if (original.Proof is { } proof) adapter.CommitStorage(proof);
        adapter.Write(context, original.AfterRaw);
        document = original.After; moduleRaw = original.AfterRaw; modulePresent = true;
        checkedStorageRevision = adapter.Storage.Revision; display = original.Display;
        operation = null; LastOutcome = ServerRoomOutcome.Committed;
        if (original.Proof != null)
        {
            // Refresh selects the projection before notifying observers. A listener can
            // throw or change sessions, so acknowledge only this exact published graph.
            try { adapter.Refresh(); }
            finally
            {
                if (ReferenceEquals(bound, context) && adapter.IsCurrent(context) &&
                    ReferenceEquals(context.Writer.ManagedView(), original.Proof.AfterDocument))
                    checkedStorageRevision = adapter.Storage.Revision;
            }
        }
        try { Notify(); }
        catch (Exception failure)
        {
            LastFailure = failure;
            adapter.Report("notification", failure);
        }
        adapter.Wake();
    }
    private bool RecoverOperation() => !executing;
    internal void WorldChanged(PlayerStore owner)
    {
        if (!adapter.Enabled || bound == null || !ReferenceEquals(bound.Owner, owner) || !OwnerCurrent()) return;
        var context = bound;
        adapter.Schedule(() =>
        {
            if (!adapter.Enabled || !ReferenceEquals(bound, context) || !adapter.IsCurrent(context)) return false;
            if (!RecoverOperation()) return false;
            if (!NightPending) InitializeMarket();
            if (ValidateCurrent()) { RefreshDisplay(); Notify(); }
            return false; // A real new event, never Pending, requests another observation.
        });
    }
    internal bool BeforeSave() => true;
    internal bool BeforeSessionChange() => true;
    internal void SessionLeaving()
    {
        if (bound == null) return;
        operation = null;
        adapter.CancelScheduled(); bound = null; document = null; moduleRaw = error = null;
        modulePresent = false; checkedStorageRevision = -1; night = null; sleepRequested = false; nightError = null;
        display = ServerRoomDisplay.Empty(); Notify();
    }
    internal void PrepareRelease() => SessionLeaving();
    internal void Release()
    {
        if (bound != null) SessionLeaving();
        if (!attached) return;
        adapter.Storage.Changed -= StorageChanged; attached = false;
    }
    private ServerRoomDisplay.Snapshot BuildDisplay(ServerRoomState.Document value) => new(true, error, value.Revision,
        value.Enabled, NightPending, ServerRoomState.HighestTier(value), ServerRoomState.UnlockedSlots(value), value.Market.QuoteDay,
        value.Coins.Select((coin, index) => new ServerRoomDisplay.Wallet(coin.Id, coin.MicroUnits, coin.BoughtMicro,
            coin.MinedMicro, coin.Cost, value.Market.Initialized ? value.Market.Prices[index] : 0m)),
        value.Racks.Select(rack => new ServerRoomDisplay.Rack(rack.RackIndex, rack.RecordId, rack.Kind, rack.PoweredOn,
            rack.CoinId, rack.Priority, rack.Mode, ServerRoomEconomy.Health(value, rack.UniqueId))));
    private void RefreshDisplay() { display = document == null ? ServerRoomDisplay.Empty(error) : BuildDisplay(document); }
    private void Notify()
    {
        if (Changed == null) return;
        var failures = new List<Exception>();
        foreach (Action listener in Changed.GetInvocationList())
            try { listener(); } catch (Exception failure) { failures.Add(failure); }
        if (failures.Count != 0) throw new AggregateException("机房记录已生效，但状态通知尚未全部完成。", failures);
    }
}
