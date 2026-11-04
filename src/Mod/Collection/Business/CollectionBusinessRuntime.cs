using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Collection;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

// One driver owns source execution, payment observations and completed native
// receipt facts. Physical rewards/candidates remain owned by CollectionRewards.
internal sealed partial class CollectionBusinessRuntime
{
    private sealed class Publication
    {
        internal readonly CollectionBusinessContext Context;
        internal FormalStoragePublication Proof;
        internal readonly Action? Committed;
        internal bool Attempted;
        internal readonly bool UnpaidShopPrepare;
        internal Publication(CollectionBusinessContext context, FormalStoragePublication proof, Action? committed, bool unpaidShopPrepare)
        { Context = context; Proof = proof; Committed = committed; UnpaidShopPrepare = unpaidShopPrepare; }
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
    private readonly CollectionShopView shop;
    private readonly CollectionQuestDialogue dialogue;
    private Publication? publication;
    private Projection? projection;
    private CollectionBusinessContext? bound;
    private bool executing, advancingSources, lastRunFaulted;
    private object? operation;
    private CollectionBusinessOutcome outcome;
    internal CollectionBusinessRuntime(CollectionBusinessAdapter adapter)
    { this.adapter = adapter; shop = new CollectionShopView(this); dialogue = new CollectionQuestDialogue(this, adapter); }
    internal bool Pending => executing || publication != null || payment != null || opening?.InProgress == true || ReceiptPending || !OwnerCurrent();
    internal bool ReceiptPending => receipts.Count != 0 || trade != null || scavenging != null || unresolvedReceipt != null;
    internal bool ShopOpen => shop.Open;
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
        unresolvedReceipt != null ? adapter.IsCurrent(unresolvedReceipt.Context) : bound == null || adapter.IsCurrent(bound);
    private CollectionBusinessOutcome Run(Action action)
    {
        if (executing || !OwnerCurrent()) return CollectionBusinessOutcome.Refused;
        executing = true; operation = new object(); lastRunFaulted = false; outcome = CollectionBusinessOutcome.Refused;
        try { adapter.TryRun(operation, action); }
        catch (Exception error)
        {
            lastRunFaulted = true; adapter.Report("operation", error);
            if (outcome != CollectionBusinessOutcome.Committed)
                outcome = publication != null || payment != null ? CollectionBusinessOutcome.Unknown : CollectionBusinessOutcome.Failed;
        }
        finally { operation = null; executing = false; }
        return outcome;
    }
    private bool Publish(CollectionBusinessContext context, IReadOnlyList<WorkroomStorageState.Record> records,
        CollectionLedger.Document ledger, Action? committed = null, bool unpaidShopPrepare = false, Payment? startingPayment = null)
    {
        if (publication != null) throw new InvalidOperationException("收藏来源仍持有原发布凭据。");
        var proof = adapter.Prepare(context, records, ledger);
        publication = new Publication(context, proof, committed, unpaidShopPrepare);
        if (startingPayment != null) payment = startingPayment;
        return ResolvePublication(retryKnownBefore: false);
    }
    private bool PublishLedger(CollectionBusinessContext context, CollectionLedger.Document ledger, Action? committed = null, bool unpaidShopPrepare = false, Payment? startingPayment = null) =>
        Publish(context, adapter.State.Items, ledger, committed, unpaidShopPrepare, startingPayment);
    private bool ResolvePublication(bool retryKnownBefore)
    {
        var original = publication!;
        adapter.RequireCurrent(original.Context);
        if (!original.Attempted)
        {
            original.Attempted = true;
            try { adapter.Apply(original.Proof); }
            catch (Exception error) { lastRunFaulted = true; adapter.Report("publication", error); }
        }
        var observed = adapter.Inspect(original.Context, original.Proof);
        if (observed == CashRepairOutcome.Unknown) { outcome = CollectionBusinessOutcome.Unknown; return false; }
        if (observed == CashRepairOutcome.NotCommitted)
        {
            if (original.UnpaidShopPrepare && payment is { Kind: PaymentKind.ShopDebit, Attempted: false })
            {
                publication = null; payment = null; outcome = CollectionBusinessOutcome.Refused;
                return true; // No debit and no prepared image ever became authoritative.
            }
            if (!retryKnownBefore) { outcome = CollectionBusinessOutcome.Waiting; return false; }
            // This is now a proved Before stage. Reuse the fixed After graph,
            // never rebuild a loan/factory/cash operation from a UI callback.
            original.Proof = adapter.Reprepare(original.Context, original.Proof); original.Attempted = false;
            return ResolvePublication(retryKnownBefore: false);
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
    internal bool BeforeSave()
    {
        if (executing || questTransfer != null || !OwnerCurrent()) return false;
        if (publication != null) Run(() => ResolvePublication(retryKnownBefore: true));
        if (publication != null) return false;
        if (payment != null) Run(RecoverPayment);
        if (payment != null) return false;
        Drain();
        if (ReceiptPending || publication != null) return false;
        AdvanceSources();
        if (Pending) return false;
        if (!adapter.State.Ready) return true;
        var state = Current;
        return state.Quests["xiya"].Phase != "payment" && !state.Shops.Purchases.Any(item => item.Phase == "prepared");
    }
    internal bool BeforeSessionChange() => BeforeSave();
    internal void SessionReady()
    {
        if (!BeforeSave()) return;
        bound = adapter.ReadContext();
        WorldChanged();
    }
    internal void SessionLeaving()
    {
        if (!BeforeSessionChange()) throw new InvalidOperationException("收藏来源原凭据尚未完成，不能切换会话。");
        bound = null; projection = null; opening = null;
        SceneChanged();
    }
    internal void SceneChanged()
    {
        shopGeneration++; questGeneration++;
        var cleanup = new OwnedUiCleanup();
        cleanup.Run("collection-shop", shop.Close); cleanup.Run("collection-dialogue", dialogue.Close);
        cleanup.ThrowIfFailed();
        restoredClient = departingClient = UiReference.Zero;
        // A scene never drops a source proof, payment observation or receipt.
    }
    internal void CloseShop() { shopGeneration++; shop.Close(); }
    internal void PrepareRelease()
    {
        if (!BeforeSessionChange()) throw new InvalidOperationException("收藏来源原凭据未完成，不能释放所有者。");
        // End admission before the driver stops. UI references remain with their
        // concrete owners and can be cleaned independently after processing stops.
        bound = null; projection = null; opening = null;
    }
    internal void Release() => SceneChanged();
    internal void WorldChanged()
    {
        if (executing || !OwnerCurrent()) return;
        BeforeSave();
        if (Pending || questTransfer != null || !adapter.State.Ready) return;
        RestoreMerchant();
        AdvanceSources();
    }
    private void Present(Action effect)
    { try { effect(); } catch (Exception error) { adapter.Report("presentation", error); } }
    internal void AttachDialogue(ref Dialogue root) => dialogue.Attach(ref root);
    internal void NativeFailure(string phase, object scope, Exception error)
    {
        var context = bound ?? adapter.NativeContext();
        if (context != null) unresolvedReceipt = new ReceiptFault(context, scope, error);
        adapter.Report(phase, error);
    }
    internal CollectionBusinessContext? NativeEntryContext() => OwnerCurrent() ? adapter.ReadContext() : null;
    internal void Report(string phase, Exception error) => adapter.Report(phase, error);
}
