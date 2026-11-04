using System;
using PCExpansion.Logic.Collection;

namespace PCExpansion;

internal sealed class CollectionRoomContext
{
    internal readonly object Owner;
    internal readonly string? Run;
    internal readonly string TypeId, InstanceId, Locale;
    internal readonly int Slot;
    internal readonly long Epoch, Revision, BenefitsRevision, PresentationRevision;
    internal CollectionRoomContext(object owner, string? run, int slot, long epoch, long revision,
        long benefitsRevision, long presentationRevision, string typeId, string instanceId, string locale)
    {
        Owner = owner; Run = run; Slot = slot; Epoch = epoch; Revision = revision;
        BenefitsRevision = benefitsRevision; PresentationRevision = presentationRevision;
        TypeId = typeId; InstanceId = instanceId; Locale = locale;
    }
    internal bool Same(CollectionRoomContext other) => ReferenceEquals(Owner, other.Owner) && Run == other.Run &&
        Slot == other.Slot && Epoch == other.Epoch && Revision == other.Revision &&
        BenefitsRevision == other.BenefitsRevision && PresentationRevision == other.PresentationRevision &&
        TypeId == other.TypeId && InstanceId == other.InstanceId && Locale == other.Locale;
}
internal interface ICollectionRoomFacts
{
    CollectionRoomContext Context { get; }
    CollectionRoomInput Input { get; }
}
internal interface ICollectionRoomCommand
{
    bool Commit();
    RepairPublicationState Inspect();
    string Refusal { get; }
}
internal interface ICollectionRoomAdapter
{
    bool RecoverOthers();
    bool TryRunCommand(object lease, Action action);
    CollectionRoomContext? ReadContext(string typeId, string instanceId, long epoch);
    bool IsCurrent(CollectionRoomContext context);
    ICollectionRoomFacts? Capture(CollectionRoomContext context);
    string Text(string reason);
    ICollectionRoomCommand CreateCommand(ICollectionRoomFacts facts, CollectionRoomAction action, Func<bool> active);
    void Report(string phase, Exception error);
}
internal enum CollectionRoomOutcome { Rejected, Stale, Committed, Failed, Unknown }

// One displayed target and one original publication receipt. Views are disposable;
// a pending command remains owned here until the actual writer can classify it.
internal sealed class CollectionRoomRuntime
{
    internal sealed class PreviewToken
    {
        internal readonly CollectionRoomRuntime Owner;
        internal readonly long Generation;
        internal readonly ICollectionRoomFacts Facts;
        internal readonly CollectionRoomPlan Plan;
        internal bool Used;
        internal PreviewToken(CollectionRoomRuntime owner, long generation, ICollectionRoomFacts facts, CollectionRoomPlan plan)
        { Owner = owner; Generation = generation; Facts = facts; Plan = plan; }
    }
    internal sealed class View
    {
        internal readonly PreviewToken? Token;
        internal readonly string Status;
        internal bool CanDisplay => Token?.Plan.Allows(CollectionRoomAction.Display) == true;
        internal bool CanWithdraw => Token?.Plan.Allows(CollectionRoomAction.Withdraw) == true;
        internal View(PreviewToken? token, string status)
        { Token = token; Status = status; }
    }

    private readonly ICollectionRoomAdapter adapter;
    private View? view;
    private long generation;
    private bool executing, faulted;
    private object? operation;
    private ICollectionRoomCommand? pending;
    internal CollectionRoomRuntime(ICollectionRoomAdapter adapter) { this.adapter = adapter; }
    internal bool Pending => executing || pending != null;
    internal bool InProgress => executing;
    internal bool OwnsOperation(object lease) => executing && pending == null && ReferenceEquals(operation, lease);
    internal void ResetPreviews() { generation++; view = null; }
    internal void OpenPreview()
    {
        ResetPreviews();
        if (executing || !RecoverPending() || !adapter.RecoverOthers()) return;
        faulted = false;
    }
    internal View Preview(string typeId, string instanceId, long epoch)
    {
        if (Pending || faulted) return Refused();
        var ticket = generation;
        executing = true; operation = new object();
        View? result = null;
        try
        {
            adapter.TryRunCommand(operation, () =>
            {
                var context = adapter.ReadContext(typeId, instanceId, epoch);
                if (context == null || ticket != generation) return;
                if (view?.Token is { Used: false } old && old.Generation == ticket && old.Facts.Context.Same(context))
                { result = view; return; }
                var facts = adapter.Capture(context);
                if (facts == null || ticket != generation || !adapter.IsCurrent(context)) return;
                var plan = CollectionRoom.Quote(facts.Input);
                if (ticket != generation || !adapter.IsCurrent(context)) return;
                result = new View(new PreviewToken(this, ticket, facts, plan), "");
            });
            if (ticket != generation || result?.Token != null && !adapter.IsCurrent(result.Token.Facts.Context)) result = null;
            if (result?.Token != null) view = result;
        }
        catch (Exception error)
        {
            result = null;
            if (ticket == generation) { faulted = true; ResetPreviews(); }
            Report("preview", error);
        }
        finally { operation = null; executing = false; }
        return result ?? Refused();
    }
    private View Refused() => new(null, adapter.Text("unavailable"));
    private bool Owns(PreviewToken? token) => token != null && ReferenceEquals(token.Owner, this) &&
        token.Generation == generation && !token.Used;
    internal bool CanConfirm(PreviewToken? token, CollectionRoomAction action) =>
        !Pending && !faulted && Owns(token) && token!.Plan.Allows(action);
    internal CollectionRoomOutcome Confirm(PreviewToken? token, CollectionRoomAction action)
    {
        if (Pending || faulted) return CollectionRoomOutcome.Rejected;
        if (!Owns(token)) return CollectionRoomOutcome.Stale;
        if (!token!.Plan.Allows(action)) return CollectionRoomOutcome.Rejected;
        token.Used = true;
        executing = true; operation = new object();
        var result = CollectionRoomOutcome.Rejected;
        try
        {
            adapter.TryRunCommand(operation, () =>
            {
                result = CollectionRoomOutcome.Failed;
                if (token.Generation != generation || !adapter.IsCurrent(token.Facts.Context))
                { result = CollectionRoomOutcome.Stale; return; }
                pending = adapter.CreateCommand(token.Facts, action, () => executing && token.Generation == generation);
                var before = CollectionRoomOutcome.Failed;
                try { if (!pending.Commit()) before = CollectionRoomOutcome.Stale; }
                catch (Exception error) { Report("commit", error); }
                result = Resolve(before);
            });
        }
        catch (Exception error)
        {
            Report("execute", error);
            if (result != CollectionRoomOutcome.Committed)
                result = pending != null ? Resolve() : CollectionRoomOutcome.Failed;
        }
        finally { operation = null; executing = false; ResetPreviews(); }
        if (result == CollectionRoomOutcome.Failed) faulted = true;
        return result;
    }
    private CollectionRoomOutcome Resolve(CollectionRoomOutcome before = CollectionRoomOutcome.Failed)
    {
        if (pending == null) return CollectionRoomOutcome.Failed;
        try
        {
            var state = pending.Inspect();
            if (state == RepairPublicationState.Unknown)
            { faulted = true; ResetPreviews(); return CollectionRoomOutcome.Unknown; }
            pending = null;
            return state == RepairPublicationState.Committed ? CollectionRoomOutcome.Committed : before;
        }
        catch (Exception error)
        { faulted = true; ResetPreviews(); Report("inspect", error); return CollectionRoomOutcome.Unknown; }
    }
    internal bool RecoverPending()
    {
        if (executing) return false;
        if (pending == null) return true;
        executing = true;
        try { return Resolve() != CollectionRoomOutcome.Unknown; }
        finally { executing = false; }
    }
    internal void Report(string phase, Exception error)
    { try { adapter.Report(phase, error); } catch { } }
}
