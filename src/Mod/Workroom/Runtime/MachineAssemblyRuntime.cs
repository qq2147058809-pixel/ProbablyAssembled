using System;
using System.Collections.Generic;
using PCExpansion.Logic.Workroom;
using PCExpansion.Presentation.Workroom;

namespace PCExpansion;

internal sealed class MachineAssemblyContext
{
    internal readonly object Owner;
    internal readonly string? Run;
    internal readonly string Family, Locale;
    internal readonly int Slot;
    internal readonly long Epoch, Revision;
    internal MachineAssemblyContext(object owner, string? run, int slot, long epoch, long revision, string family, string locale)
    { Owner = owner; Run = run; Slot = slot; Epoch = epoch; Revision = revision; Family = family; Locale = locale; }
    internal bool Same(MachineAssemblyContext other) => ReferenceEquals(Owner, other.Owner) && Run == other.Run &&
        Slot == other.Slot && Epoch == other.Epoch && Revision == other.Revision && Family == other.Family && Locale == other.Locale;
}
internal interface IMachineAssemblyFacts
{
    MachineAssemblyContext Context { get; }
    MachineAssemblyInput Input { get; }
}
internal interface IMachineAssemblyCommand
{
    bool Commit();
    string Refusal { get; }
    RepairPublicationState Inspect();
}
internal interface IMachineAssemblyAdapter
{
    bool RecoverOthers();
    MachineAssemblyContext? ReadContext(string family, long epoch);
    bool IsCurrent(MachineAssemblyContext context);
    IMachineAssemblyFacts? Capture(MachineAssemblyContext context);
    bool Fits(IMachineAssemblyFacts facts, MachineAssemblyPlan plan);
    MachineAssemblyText Display(IMachineAssemblyFacts facts);
    IMachineAssemblyCommand CreateCommand(IMachineAssemblyFacts facts, MachineAssemblyPlan plan, Func<bool> active);
    bool TryRunCommand(object lease, Action action);
    string Text(string key);
    void Notify(string key);
    void Report(string phase, Exception error);
}
internal enum MachineAssemblyOutcome { Rejected, Stale, Committed, Failed, Unknown }

// A family preview captures one saved tree for both actions. The command owns
// the one publication receipt; UI replacement only revokes preview tickets.
internal sealed class MachineAssemblyRuntime
{
    internal sealed class PreviewToken
    {
        internal readonly MachineAssemblyRuntime Owner;
        internal readonly long Generation;
        internal readonly IMachineAssemblyFacts Facts;
        internal readonly MachineAssemblyPlan Plan;
        internal bool Used;
        internal PreviewToken(MachineAssemblyRuntime owner, long generation, IMachineAssemblyFacts facts, MachineAssemblyPlan plan)
        { Owner = owner; Generation = generation; Facts = facts; Plan = plan; }
    }
    internal sealed class View
    {
        internal readonly PreviewToken? AssembleToken, DisassembleToken;
        internal readonly bool CanAssemble, CanDisassemble;
        internal readonly string Summary, Status;
        internal View(PreviewToken? assemble, PreviewToken? disassemble, MachineAssemblyDisplay display)
        { AssembleToken = assemble; DisassembleToken = disassemble; CanAssemble = assemble?.Plan.Allowed == true;
            CanDisassemble = disassemble?.Plan.Allowed == true; Summary = display.Summary; Status = display.Status; }
    }
    private readonly IMachineAssemblyAdapter adapter;
    private readonly Dictionary<string, View> views = new(StringComparer.Ordinal);
    private long generation;
    private bool executing, faulted;
    private object? operation;
    private IMachineAssemblyCommand? pending;
    internal MachineAssemblyRuntime(IMachineAssemblyAdapter adapter) { this.adapter = adapter; }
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
    internal View Preview(string family, long epoch)
    {
        if (Pending || faulted) return Refused();
        var ticket = generation;
        executing = true; operation = new object();
        View? result = null;
        try
        {
            adapter.TryRunCommand(operation, () =>
            {
                var context = adapter.ReadContext(family, epoch);
                if (context == null || ticket != generation) return;
                if (views.TryGetValue(family, out var cached) && cached.AssembleToken != null &&
                    !cached.AssembleToken.Used && cached.DisassembleToken != null && !cached.DisassembleToken.Used &&
                    cached.AssembleToken.Generation == ticket && cached.AssembleToken.Facts.Context.Same(context))
                { result = cached; return; }
                var facts = adapter.Capture(context);
                if (facts == null || ticket != generation || !adapter.IsCurrent(context)) return;
                MachineAssemblyPlan Plan(MachineAssemblyMode mode)
                {
                    var plan = MachineAssembly.Quote(facts.Input, mode);
                    return plan.Allowed && !adapter.Fits(facts, plan) ? new MachineAssemblyPlan(mode, "full", plan.OpenBox) : plan;
                }
                var assemble = Plan(MachineAssemblyMode.Assemble);
                var disassemble = Plan(MachineAssemblyMode.Disassemble);
                var display = MachineAssemblyPresentation.Build(adapter.Display(facts));
                if (ticket != generation || !adapter.IsCurrent(context)) return;
                result = new View(new PreviewToken(this, ticket, facts, assemble), new PreviewToken(this, ticket, facts, disassemble), display);
            });
            if (ticket != generation || result?.AssembleToken != null && !adapter.IsCurrent(result.AssembleToken.Facts.Context)) result = null;
            if (result?.AssembleToken != null) views[family] = result;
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
    private View Refused() => new(null, null, new MachineAssemblyDisplay("", adapter.Text("unavailable")));
    private bool Owns(PreviewToken? token) => token != null && ReferenceEquals(token.Owner, this) &&
        token.Generation == generation && !token.Used;
    internal bool CanConfirm(PreviewToken? token) => !Pending && !faulted && Owns(token) && token!.Plan.Allowed;
    internal MachineAssemblyOutcome Confirm(PreviewToken? token)
    {
        if (Pending || faulted) return MachineAssemblyOutcome.Rejected;
        if (!Owns(token)) { Feedback("wrong_slot"); return MachineAssemblyOutcome.Stale; }
        if (!token!.Plan.Allowed) { Feedback(token.Plan.Refusal); return MachineAssemblyOutcome.Rejected; }
        token.Used = true;
        executing = true; operation = new object();
        var result = MachineAssemblyOutcome.Rejected;
        var refusal = "wrong_slot";
        try
        {
            adapter.TryRunCommand(operation, () =>
            {
                result = MachineAssemblyOutcome.Failed;
                if (!adapter.IsCurrent(token.Facts.Context) || token.Generation != generation)
                { result = MachineAssemblyOutcome.Stale; return; }
                pending = adapter.CreateCommand(token.Facts, token.Plan, () => token.Generation == generation && executing);
                var command = pending;
                var before = MachineAssemblyOutcome.Failed;
                try { if (!command.Commit()) before = MachineAssemblyOutcome.Stale; }
                catch (Exception error) { Report("commit", error); }
                result = Resolve(before);
                if (result == MachineAssemblyOutcome.Stale) refusal = command.Refusal;
            });
        }
        catch (Exception error)
        {
            Report("execute", error);
            if (result != MachineAssemblyOutcome.Committed)
                result = pending != null ? Resolve() : MachineAssemblyOutcome.Failed;
        }
        finally { operation = null; executing = false; ResetPreviews(); }
        if (result == MachineAssemblyOutcome.Failed) faulted = true;
        Feedback(result == MachineAssemblyOutcome.Committed ?
            token.Plan.Mode == MachineAssemblyMode.Assemble ? "assembled" : "disassembled" :
            result == MachineAssemblyOutcome.Stale ? refusal : "unavailable");
        return result;
    }
    private MachineAssemblyOutcome Resolve(MachineAssemblyOutcome before = MachineAssemblyOutcome.Failed)
    {
        if (pending == null) return MachineAssemblyOutcome.Failed;
        try
        {
            var state = pending.Inspect();
            if (state == RepairPublicationState.Unknown)
            { faulted = true; ResetPreviews(); return MachineAssemblyOutcome.Unknown; }
            pending = null;
            return state == RepairPublicationState.Committed ? MachineAssemblyOutcome.Committed : before;
        }
        catch (Exception error)
        { faulted = true; ResetPreviews(); Report("inspect", error); return MachineAssemblyOutcome.Unknown; }
    }
    internal bool RecoverPending()
    {
        if (executing) return false;
        if (pending == null) return true;
        executing = true;
        try { return Resolve() != MachineAssemblyOutcome.Unknown; }
        finally { executing = false; }
    }
    private void Feedback(string key)
    { try { adapter.Notify(key); } catch (Exception error) { Report("feedback", error); } }
    private void Report(string phase, Exception error)
    { try { adapter.Report(phase, error); } catch { } }
}
