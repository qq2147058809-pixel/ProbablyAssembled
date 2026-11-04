using System;
using System.Collections.Generic;
using PCExpansion.Logic.Workroom;
using PCExpansion.Presentation.Workroom;

namespace PCExpansion;

internal sealed class BatchRecyclingContext
{
    internal readonly object Owner;
    internal readonly string? Run;
    internal readonly int Slot;
    internal readonly long Epoch, Revision;
    internal BatchRecyclingContext(object owner, string? run, int slot, long epoch, long revision)
    { Owner = owner; Run = run; Slot = slot; Epoch = epoch; Revision = revision; }
}
internal interface IBatchRecyclingFacts
{
    BatchRecyclingContext Context { get; }
    IReadOnlyList<RecyclingSourceFacts> Sources { get; }
    string MaterialId { get; }
    long MaterialValue { get; }
    int RecoveryPercent { get; }
}
internal interface IBatchRecyclingCommand
{
    bool Commit();
    string Refusal { get; }
    RepairPublicationState Inspect();
}
internal interface IBatchRecyclingAdapter
{
    bool RecoverOthers();
    BatchRecyclingContext? ReadContext(long epoch);
    bool IsCurrent(BatchRecyclingContext context);
    IBatchRecyclingFacts? Capture(BatchRecyclingContext context, IReadOnlyList<string> ids, string materialId);
    bool Fits(IBatchRecyclingFacts facts, RecyclingPlan plan);
    IBatchRecyclingCommand CreateCommand(IBatchRecyclingFacts facts, RecyclingPlan plan, Func<bool> active);
    bool TryRunCommand(object lease, Action action);
    string Text(string key, params object[] args);
    string MaterialName(string id);
    void Notify(string key);
    void Report(string phase, Exception error);
    int MaxOutputs { get; }
}
internal enum BatchRecyclingOutcome { Rejected, Stale, Committed, Failed, Unknown }

// One owner holds both display tickets and an unresolved forward publication.
// Resetting a window revokes tickets; it never releases the original command.
internal sealed class BatchRecyclingRuntime
{
    internal sealed class PreviewToken
    {
        internal readonly BatchRecyclingRuntime Owner;
        internal readonly long Generation;
        internal readonly IBatchRecyclingFacts Facts;
        internal readonly RecyclingPlan Plan;
        internal bool Used;
        internal PreviewToken(BatchRecyclingRuntime owner, long generation, IBatchRecyclingFacts facts, RecyclingPlan plan)
        { Owner = owner; Generation = generation; Facts = facts; Plan = plan; }
    }
    internal sealed class View
    {
        internal readonly PreviewToken? Token;
        internal readonly bool Allowed;
        internal readonly string Reason, Summary, MaterialId;
        internal readonly long TotalValue, Budget, MaterialValue, OutputCount, Remainder;
        internal readonly int RecoveryPercent;
        internal View(PreviewToken? token, bool allowed, string reason, string summary, long total = 0,
            long budget = 0, long unitValue = 0, long count = 0, long remainder = 0, int percent = 0)
        { Token = token; Allowed = allowed; Reason = reason; Summary = summary; TotalValue = total; Budget = budget;
            MaterialValue = unitValue; OutputCount = count; Remainder = remainder; RecoveryPercent = percent; MaterialId = token?.Facts.MaterialId ?? ""; }
    }
    private readonly IBatchRecyclingAdapter adapter;
    private long generation;
    private bool executing, faulted;
    private object? operation;
    private IBatchRecyclingCommand? pending;
    internal BatchRecyclingRuntime(IBatchRecyclingAdapter adapter) { this.adapter = adapter; }
    internal bool Pending => executing || pending != null;
    internal bool InProgress => executing;
    internal bool OwnsOperation(object lease) => executing && pending == null && ReferenceEquals(operation, lease);
    internal void ResetPreviews() { generation++; }
    internal void OpenPreview()
    {
        ResetPreviews();
        if (executing || !adapter.RecoverOthers() || !RecoverPending()) return;
        faulted = false;
    }
    internal View Preview(IReadOnlyList<string> ids, string materialId, long epoch)
    {
        if (Pending || faulted) return Unavailable();
        var ticket = ++generation;
        executing = true;
        operation = new object();
        View? result = null;
        try
        {
            adapter.TryRunCommand(operation, () =>
            {
                var context = adapter.ReadContext(epoch);
                if (context == null || ticket != generation) return;
                var facts = adapter.Capture(context, ids, materialId);
                if (facts == null || ticket != generation || !adapter.IsCurrent(context))
                { result = Refused("changed"); return; }
                var plan = Recycling.Quote(facts.Sources, materialId, facts.RecoveryPercent, facts.MaterialValue, adapter.MaxOutputs);
                if (plan.Allowed && !adapter.Fits(facts, plan))
                    plan = new RecyclingPlan("full", plan.TotalValue, plan.Budget, plan.OutputCount, plan.Spent, plan.Remainder);
                if (ticket != generation || !adapter.IsCurrent(context))
                { result = Refused("changed"); return; }
                var display = BatchRecyclingPresentation.Build(new BatchRecyclingInput(facts.Sources.Count,
                    adapter.Text("summary", facts.Sources.Count, plan.TotalValue, plan.Budget, adapter.MaterialName(materialId),
                        facts.MaterialValue, plan.OutputCount, plan.Remainder, facts.RecoveryPercent),
                    plan.Allowed ? "" : adapter.Text(plan.Reason), adapter.Text("empty"), plan.Allowed));
                if (ticket != generation || !adapter.IsCurrent(context))
                { result = Refused("changed"); return; }
                result = new View(new PreviewToken(this, ticket, facts, plan), display.Allowed, plan.Reason, display.Summary,
                    plan.TotalValue, plan.Budget, facts.MaterialValue, plan.OutputCount, plan.Remainder, facts.RecoveryPercent);
            });
            if (ticket != generation || result?.Token != null && !adapter.IsCurrent(result.Token.Facts.Context))
                result = Refused("changed");
        }
        catch (Exception error)
        {
            result = null;
            if (ticket == generation) { faulted = true; ResetPreviews(); }
            Report("preview", error);
        }
        finally { operation = null; executing = false; }
        return result ?? Unavailable();
    }
    private View Refused(string reason) => new(null, false, reason, adapter.Text(reason));
    private View Unavailable() => Refused("unavailable");
    private bool Owns(PreviewToken? token) => token != null && ReferenceEquals(token.Owner, this) &&
        token.Generation == generation && !token.Used;
    internal BatchRecyclingOutcome Confirm(PreviewToken? token)
    {
        if (Pending || faulted) return BatchRecyclingOutcome.Rejected;
        if (!Owns(token)) { Feedback("changed"); return BatchRecyclingOutcome.Stale; }
        if (!token!.Plan.Allowed) { Feedback(token.Plan.Reason); return BatchRecyclingOutcome.Rejected; }
        token.Used = true;
        executing = true; operation = new object();
        var result = BatchRecyclingOutcome.Rejected;
        var refusal = "changed";
        try
        {
            adapter.TryRunCommand(operation, () =>
            {
                result = BatchRecyclingOutcome.Failed;
                if (!adapter.IsCurrent(token.Facts.Context) || token.Generation != generation)
                { result = BatchRecyclingOutcome.Stale; return; }
                pending = adapter.CreateCommand(token.Facts, token.Plan,
                    () => token.Generation == generation && executing);
                var command = pending;
                var before = BatchRecyclingOutcome.Failed;
                try
                {
                    if (!command.Commit()) before = BatchRecyclingOutcome.Stale;
                }
                catch (Exception error) { Report("commit", error); }
                result = Resolve(before);
                if (result == BatchRecyclingOutcome.Stale) refusal = command.Refusal;
            });
        }
        catch (Exception error)
        {
            Report("execute", error);
            // The storage lease's finally can fail after a successful publication.
            if (result != BatchRecyclingOutcome.Committed)
                result = pending != null ? Resolve() : BatchRecyclingOutcome.Failed;
        }
        finally { operation = null; executing = false; }
        if (result == BatchRecyclingOutcome.Failed) faulted = true;
        Feedback(result == BatchRecyclingOutcome.Committed ? "done" : result == BatchRecyclingOutcome.Stale ? refusal : "unavailable");
        return result;
    }
    private BatchRecyclingOutcome Resolve(BatchRecyclingOutcome before = BatchRecyclingOutcome.Failed)
    {
        if (pending == null) return BatchRecyclingOutcome.Failed;
        try
        {
            var state = pending.Inspect();
            if (state == RepairPublicationState.Unknown)
            { faulted = true; ResetPreviews(); return BatchRecyclingOutcome.Unknown; }
            pending = null;
            return state == RepairPublicationState.Committed ? BatchRecyclingOutcome.Committed : before;
        }
        catch (Exception error)
        { faulted = true; ResetPreviews(); Report("inspect", error); return BatchRecyclingOutcome.Unknown; }
    }
    internal bool RecoverPending()
    {
        if (executing) return false;
        if (pending == null) return true;
        executing = true;
        try { return Resolve() != BatchRecyclingOutcome.Unknown; }
        finally { executing = false; }
    }
    private void Feedback(string key)
    { try { adapter.Notify(key); } catch (Exception error) { Report("feedback", error); } }
    private void Report(string phase, Exception error)
    { try { adapter.Report(phase, error); } catch { } }
}
