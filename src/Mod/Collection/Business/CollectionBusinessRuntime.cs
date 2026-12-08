using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Collection;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

// Source execution is synchronous. Failed publications/payments are dropped;
// physical reward attempt facts remain in the collection ledger.
internal sealed partial class CollectionBusinessRuntime
{
    private sealed class Publication
    {
        internal readonly CollectionBusinessContext Context;
        internal FormalStoragePublication Proof;
        internal readonly Action? Committed;
        internal Publication(CollectionBusinessContext context, FormalStoragePublication proof, Action? committed)
        { Context = context; Proof = proof; Committed = committed; }
    }
    private sealed class Projection
    {
        internal readonly long Epoch, Revision;
        internal readonly CollectionLedger.Document Ledger;
        internal readonly CollectionShopsState.Document Shops;
        internal readonly Dictionary<string, CollectionQuestsState.Node> Quests;
        internal Projection(long epoch, long revision, CollectionLedger.Document ledger)
        {
            Epoch = epoch; Revision = revision; Ledger = ledger;
            Shops = ledger.Progress.Data.TryGetValue(CollectionShopsState.Key, out var raw) ? CollectionShopsState.Read(raw) : new();
            Quests = CollectionQuestsState.Names.ToDictionary(name => name, name => CollectionQuestsState.Read(ledger.Progress.Data, name));
        }
    }
    private readonly CollectionBusinessAdapter adapter;
    private readonly CollectionQuestDialogue dialogue;
    private Publication? publication;
    private Projection? projection;
    private CollectionBusinessContext? bound;
    private bool executing, advancingSources, lastRunFaulted;
    private object? operation;
    private CollectionBusinessOutcome outcome;
    internal CollectionBusinessRuntime(CollectionBusinessAdapter adapter)
    { this.adapter = adapter; dialogue = new CollectionQuestDialogue(this, adapter); }
    internal bool Pending => executing || publication != null || payment != null || opening?.InProgress == true || ReceiptPending || !OwnerCurrent();
    internal bool ReceiptPending => receipts.Count != 0 || trade != null || scavenging != null;
    internal bool OwnsOperation(object lease) => executing && ReferenceEquals(operation, lease);
    private Projection Current
    {
        get
        {
            if (!OwnerCurrent()) throw new InvalidOperationException("收藏来源不属于当前会话。");
            var state = adapter.State;
            if (!state.Ready) throw new InvalidOperationException("收藏来源状态未就绪。");
            if (projection == null || projection.Epoch != state.Epoch || projection.Revision != state.Revision)
                projection = new Projection(state.Epoch, state.Revision, CollectionAcquisition.Current);
            return projection;
        }
    }
    private CollectionLedger.Document CandidateLedger() => CollectionStateCodec.CloneValidated(Current.Ledger);
    private bool OwnerCurrent() => publication != null ? adapter.IsCurrent(publication.Context) :
        questTransfer != null ? adapter.IsCurrent(questTransfer.Token.Context) :
        payment != null ? adapter.IsCurrent(payment.Context) :
        trade != null ? adapter.IsCurrent(trade.Context) : scavenging != null ? adapter.IsCurrent(scavenging.Context) :
        receipts.Count != 0 ? adapter.IsCurrent(receipts.Peek().Context) :
        bound == null || adapter.IsCurrent(bound);
    internal bool RecoveringOriginal { get; private set; }
    private CollectionBusinessOutcome RunOriginal(Action action)
    {
        if (publication == null && payment == null && receipts.Count == 0) return CollectionBusinessOutcome.Refused;
        var previous = RecoveringOriginal;
        RecoveringOriginal = true;
        try { return Run(action); }
        finally { RecoveringOriginal = previous; }
    }
    private CollectionBusinessOutcome Run(Action action)
    {
        if (executing || !OwnerCurrent()) return CollectionBusinessOutcome.Refused;
        executing = true; operation = new object(); lastRunFaulted = false; outcome = CollectionBusinessOutcome.Refused;
        try { adapter.TryRun(operation, action); }
        catch (Exception error)
        {
            lastRunFaulted = true;
            if (outcome is not (CollectionBusinessOutcome.Committed or CollectionBusinessOutcome.Unknown))
                outcome = publication != null || payment != null ? CollectionBusinessOutcome.Unknown : CollectionBusinessOutcome.Failed;
            adapter.Report("operation", error);
        }
        finally
        {
            if (outcome is CollectionBusinessOutcome.Failed or CollectionBusinessOutcome.Unknown)
            {
                publication = null; payment = null; questTransfer = null; receipts.Clear();
            }
            operation = null; executing = false;
        }
        return outcome;
    }
    private bool Publish(CollectionBusinessContext context, IReadOnlyList<WorkroomStorageState.Record> records,
        CollectionLedger.Document ledger, Action? committed = null, Payment? startingPayment = null)
    {
        if (publication != null) throw new InvalidOperationException("收藏来源仍持有原发布凭据。");
        var proof = adapter.Prepare(context, records, ledger);
        publication = new Publication(context, proof, committed);
        if (startingPayment != null) payment = startingPayment;
        outcome = CollectionBusinessOutcome.Failed;
        try { return ResolvePublication(); }
        finally
        {
            publication = null;
            if (outcome != CollectionBusinessOutcome.Committed) payment = null;
        }
    }
    private bool PublishLedger(CollectionBusinessContext context, CollectionLedger.Document ledger, Action? committed = null, Payment? startingPayment = null) =>
        Publish(context, adapter.State.Items, ledger, committed, startingPayment);
    private bool ResolvePublication()
    {
        var original = publication!;
        adapter.RequireCurrent(original.Context);
        try { adapter.Apply(original.Proof); }
        catch (Exception error) { lastRunFaulted = true; adapter.Report("publication", error); }
        var observed = adapter.Inspect(original.Context, original.Proof);
        if (observed != CashRepairOutcome.Committed)
        {
            publication = null; payment = null;
            outcome = observed == CashRepairOutcome.Unknown ? CollectionBusinessOutcome.Unknown : CollectionBusinessOutcome.Failed;
            return false;
        }
        adapter.Refresh(original.Context);
        publication = null;
        outcome = CollectionBusinessOutcome.Committed;
        // Continuations only transfer responsibility to retained fields or
        // remove an already-committed private receipt prefix; native work runs
        // after that owner has been installed.
        original.Committed?.Invoke();
        return publication == null;
    }
    // Save is not a recovery trigger. Only an executing native operation owns
    // an exclusion window; no debit, reward, receipt or publication is replayed.
    internal bool BeforeSave() => BeforeSessionChange() && trade == null;
    internal bool BeforeSessionChange() => !executing && publication == null && payment == null &&
        questTransfer == null && scavenging == null;
    internal void SessionReady()
    {
        if (!BeforeSessionChange() || trade != null && adapter.IsCurrent(trade.Context)) return;
        bound = adapter.ReadContext();
        // A synchronous load can finish inside the old native checkout. Its remaining
        // callbacks still see the old scope until its outermost finalizer returns.
        if (trade == null) ActivateBoundSession();
    }
    private void ActivateBoundSession()
    {
        if (bound != null)
        {
            ObserveOwnership(bound.Owner, migrated: true);
            if (bound.Owner.storeState == PlayerStore.StoreState.OPEN)
                opening = new Opening(bound, adapter.Day);
        }
        WorldChanged();
    }
    internal void SessionLeaving()
    {
        if (!BeforeSessionChange()) throw new InvalidOperationException("收藏来源原凭据尚未完成，不能切换会话。");
        bound = null; projection = null; opening = null; unresolvedReceipt = null;
        ownership = null; arrival = null; departure = null;
        SceneChanged();
    }
    internal void SceneChanged()
    {
        questGeneration++;
        var cleanup = new OwnedUiCleanup();
        cleanup.Run("collection-dialogue", dialogue.Close);
        cleanup.ThrowIfFailed();
        departingClient = UiReference.Zero;
        departingContext = null;
        suppliedAye = null;
        publication = null; payment = null; questTransfer = null; receipts.Clear();
    }
    internal void PrepareRelease()
    {
        if (!BeforeSave()) throw new InvalidOperationException("收藏来源原凭据未完成，不能释放所有者。");
        // End admission before the driver stops. UI references remain with their
        // concrete owners and can be cleaned independently after processing stops.
        bound = null; projection = null; opening = null;
        ownership = null; arrival = null; departure = null;
    }
    internal void Release() => SceneChanged();
    internal void WorldChanged()
    {
        if (!adapter.Enabled || executing || !OwnerCurrent()) return;
        // Native callbacks can enqueue while another operation owns storage.
        // Settle those unstarted observations at the scheduled world event;
        // Pending includes this queue and must not prevent its own completion.
        if (receipts.Count != 0) Drain();
        if (Pending || questTransfer != null || !adapter.State.Ready) return;
        AdvanceOwnership();
        RestoreMerchant();
        AdvanceSources();
    }
    private void Present(Action effect)
    { try { effect(); } catch (Exception error) { adapter.Report("presentation", error); } }
    internal void AttachDialogue(ref Dialogue root)
    {
        if (!AttachFishGift(ref root) && !AttachMerchantSale(ref root)) dialogue.Attach(ref root);
    }
    internal void NativeFailure(string phase, object scope, Exception error)
    {
        var context = bound ?? adapter.NativeContext();
        if (context != null) unresolvedReceipt = new ReceiptFault(context, scope, error);
        adapter.Report("dropped-progress/" + phase, error);
    }
    internal CollectionBusinessContext? NativeEntryContext() => OwnerCurrent() ? adapter.ReadContext() : null;
    internal void Report(string phase, Exception error) => adapter.Report(phase, error);
}
