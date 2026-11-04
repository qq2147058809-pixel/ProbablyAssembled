using System;
using System.Collections.Generic;
using PCExpansion.Logic.Workroom;
using PCExpansion.Presentation.Workroom;

namespace PCExpansion;

internal sealed class ComponentAssemblyContext
{
    internal readonly object Owner;
    internal readonly string? Run;
    internal readonly string Family, Locale;
    internal readonly int Slot;
    internal readonly long Epoch, Revision;
    internal readonly ComponentAssemblyMode Mode;
    internal ComponentAssemblyContext(object owner, string? run, int slot, long epoch, long revision,
        ComponentAssemblyMode mode, string family, string locale)
    { Owner = owner; Run = run; Slot = slot; Epoch = epoch; Revision = revision; Mode = mode; Family = family; Locale = locale; }
    internal bool Same(ComponentAssemblyContext other) => ReferenceEquals(Owner, other.Owner) && Run == other.Run &&
        Slot == other.Slot && Epoch == other.Epoch && Revision == other.Revision && Mode == other.Mode && Family == other.Family && Locale == other.Locale;
}
internal interface IComponentAssemblyFacts
{
    ComponentAssemblyContext Context { get; }
    ComponentAssemblyInput Input { get; }
}
internal interface IComponentAssemblyCommand
{
    bool Commit();
    string Refusal { get; }
    RepairPublicationState Inspect();
}
internal interface IComponentAssemblyAdapter
{
    bool RecoverOthers();
    ComponentAssemblyContext? ReadContext(ComponentAssemblyMode mode, string family, long epoch);
    bool IsCurrent(ComponentAssemblyContext context);
    IComponentAssemblyFacts? Capture(ComponentAssemblyContext context);
    bool Fits(IComponentAssemblyFacts facts, ComponentAssemblyPlan plan);
    ComponentAssemblyText Display(IComponentAssemblyFacts facts, ComponentAssemblyPlan plan);
    IComponentAssemblyCommand CreateCommand(IComponentAssemblyFacts facts, ComponentAssemblyPlan plan, Func<bool> active);
    bool TryRunCommand(object lease, Action action);
    string Text(string key);
    void Notify(string key);
    void Report(string phase, Exception error);
}
internal enum ComponentAssemblyOutcome { Rejected, Stale, Committed, Failed, Unknown }

// Split and assembly share one operation owner. The retained command is the sole
// authority for its publication; window replacement only revokes display tickets.
internal sealed class ComponentAssemblyRuntime
{
    internal sealed class PreviewToken
    {
        internal readonly ComponentAssemblyRuntime Owner;
        internal readonly long Generation;
        internal readonly IComponentAssemblyFacts Facts;
        internal readonly ComponentAssemblyPlan Plan;
        internal bool Used;
        internal PreviewToken(ComponentAssemblyRuntime owner, long generation, IComponentAssemblyFacts facts, ComponentAssemblyPlan plan)
        { Owner = owner; Generation = generation; Facts = facts; Plan = plan; }
    }
    internal sealed class View
    {
        internal readonly PreviewToken? Token;
        internal readonly bool Allowed, ReturnToEntry;
        internal readonly string Reason, Summary, SplitText, RichText, Status;
        internal View(PreviewToken? token, bool allowed, string reason, ComponentAssemblyDisplay display)
        { Token = token; Allowed = allowed; Reason = reason; Summary = display.Summary; SplitText = display.SplitText;
            RichText = display.RichText; Status = display.Status; ReturnToEntry = token?.Plan.Mode == ComponentAssemblyMode.Assemble; }
    }
    private readonly IComponentAssemblyAdapter adapter;
    private readonly Dictionary<string, View> views = new(StringComparer.Ordinal);
    private long generation;
    private bool executing, faulted;
    private object? operation;
    private IComponentAssemblyCommand? pending;
    internal ComponentAssemblyRuntime(IComponentAssemblyAdapter adapter) { this.adapter = adapter; }
    internal bool Pending => executing || pending != null;
    internal bool InProgress => executing;
    internal bool OwnsOperation(object lease) => executing && pending == null && ReferenceEquals(operation, lease);
    internal void ResetPreviews() { generation++; views.Clear(); }
    internal void OpenPreview()
    {
        ResetPreviews();
        if (executing || !adapter.RecoverOthers() || !RecoverPending()) return;
        faulted = false;
    }
    internal View PreviewSplit(long epoch) => Preview(ComponentAssemblyMode.Split, "", epoch);
    internal View PreviewAssembly(string family, long epoch) => Preview(ComponentAssemblyMode.Assemble, family, epoch);
    private View Preview(ComponentAssemblyMode mode, string family, long epoch)
    {
        if (Pending || faulted) return Refused("unavailable");
        var ticket = generation;
        var key = mode + "/" + family;
        executing = true; operation = new object();
        View? result = null;
        try
        {
            adapter.TryRunCommand(operation, () =>
            {
                var context = adapter.ReadContext(mode, family, epoch);
                if (context == null || ticket != generation) return;
                if (views.TryGetValue(key, out var cached) && cached.Token != null && !cached.Token.Used &&
                    cached.Token.Generation == ticket && cached.Token.Facts.Context.Same(context))
                { result = cached; return; }
                var facts = adapter.Capture(context);
                if (facts == null || ticket != generation || !adapter.IsCurrent(context))
                { result = Refused("unavailable"); return; }
                var plan = ComponentAssembly.Quote(facts.Input);
                if (plan.Allowed && !adapter.Fits(facts, plan))
                    plan = new ComponentAssemblyPlan(mode, "full", plan.ProductIdentifier, plan.Tier, plan.Value,
                        plan.Broken, plan.ExistingComposition, plan.CreatedParts);
                var display = ComponentAssemblyPresentation.Build(adapter.Display(facts, plan));
                if (ticket != generation || !adapter.IsCurrent(context)) return;
                result = new View(new PreviewToken(this, ticket, facts, plan), plan.Allowed, plan.Refusal, display);
            });
            if (ticket != generation || result?.Token != null && !adapter.IsCurrent(result.Token.Facts.Context)) result = null;
            if (result?.Token != null) views[key] = result;
        }
        catch (Exception error)
        {
            result = null;
            if (ticket == generation) { faulted = true; ResetPreviews(); }
            Report("preview", error);
        }
        finally { operation = null; executing = false; }
        return result ?? Refused("unavailable");
    }
    private View Refused(string key) => new(null, false, key, new ComponentAssemblyDisplay("", "", "", adapter.Text(key)));
    private bool Owns(PreviewToken? token) => token != null && ReferenceEquals(token.Owner, this) &&
        token.Generation == generation && !token.Used;
    internal bool CanConfirm(PreviewToken? token) => !Pending && !faulted && Owns(token) && token!.Plan.Allowed;
    internal ComponentAssemblyOutcome Confirm(PreviewToken? token)
    {
        if (Pending || faulted) return ComponentAssemblyOutcome.Rejected;
        if (!Owns(token)) { Feedback("unavailable"); return ComponentAssemblyOutcome.Stale; }
        if (!token!.Plan.Allowed) { Feedback(token.Plan.Refusal); return ComponentAssemblyOutcome.Rejected; }
        token.Used = true;
        executing = true; operation = new object();
        var result = ComponentAssemblyOutcome.Rejected;
        var refusal = "unavailable";
        try
        {
            adapter.TryRunCommand(operation, () =>
            {
                result = ComponentAssemblyOutcome.Failed;
                if (!adapter.IsCurrent(token.Facts.Context) || token.Generation != generation)
                { result = ComponentAssemblyOutcome.Stale; return; }
                pending = adapter.CreateCommand(token.Facts, token.Plan, () => token.Generation == generation && executing);
                var command = pending;
                var before = ComponentAssemblyOutcome.Failed;
                try { if (!command.Commit()) before = ComponentAssemblyOutcome.Stale; }
                catch (Exception error) { Report("commit", error); }
                result = Resolve(before);
                if (result == ComponentAssemblyOutcome.Stale) refusal = command.Refusal;
            });
        }
        catch (Exception error)
        {
            Report("execute", error);
            if (result != ComponentAssemblyOutcome.Committed)
                result = pending != null ? Resolve() : ComponentAssemblyOutcome.Failed;
        }
        finally { operation = null; executing = false; views.Clear(); }
        if (result == ComponentAssemblyOutcome.Failed) faulted = true;
        Feedback(result == ComponentAssemblyOutcome.Committed ?
            token.Plan.Mode == ComponentAssemblyMode.Split ? "disassembled" : "assembled" :
            result == ComponentAssemblyOutcome.Stale ? refusal : "unavailable");
        return result;
    }
    private ComponentAssemblyOutcome Resolve(ComponentAssemblyOutcome before = ComponentAssemblyOutcome.Failed)
    {
        if (pending == null) return ComponentAssemblyOutcome.Failed;
        try
        {
            var state = pending.Inspect();
            if (state == RepairPublicationState.Unknown)
            { faulted = true; ResetPreviews(); return ComponentAssemblyOutcome.Unknown; }
            pending = null;
            return state == RepairPublicationState.Committed ? ComponentAssemblyOutcome.Committed : before;
        }
        catch (Exception error)
        { faulted = true; ResetPreviews(); Report("inspect", error); return ComponentAssemblyOutcome.Unknown; }
    }
    internal bool RecoverPending()
    {
        if (executing) return false;
        if (pending == null) return true;
        executing = true;
        try { return Resolve() != ComponentAssemblyOutcome.Unknown; }
        finally { executing = false; }
    }
    private void Feedback(string key)
    { try { adapter.Notify(key); } catch (Exception error) { Report("feedback", error); } }
    private void Report(string phase, Exception error)
    { try { adapter.Report(phase, error); } catch { } }
}
