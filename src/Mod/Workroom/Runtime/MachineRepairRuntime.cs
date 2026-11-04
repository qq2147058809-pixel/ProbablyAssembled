using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Workroom;
using PCExpansion.Presentation.Workroom;

namespace PCExpansion;

internal sealed class RepairContext
{
    internal readonly object Session;
    internal readonly string? Run;
    internal readonly int SaveSlot;
    internal readonly long Epoch, Revision, BenefitsRevision;
    internal readonly string Family, SourceId;
    internal RepairContext(object session, string? run, int saveSlot, long epoch, long revision,
        long benefitsRevision, string family, string sourceId)
    { Session = session; Run = run; SaveSlot = saveSlot; Epoch = epoch; Revision = revision;
        BenefitsRevision = benefitsRevision; Family = family; SourceId = sourceId; }
    internal bool Same(RepairContext other) => ReferenceEquals(Session, other.Session) && Run == other.Run &&
        SaveSlot == other.SaveSlot && Epoch == other.Epoch && Revision == other.Revision &&
        BenefitsRevision == other.BenefitsRevision && Family == other.Family && SourceId == other.SourceId;
}

internal interface IRepairFacts
{
    RepairContext Context { get; }
    BodyFacts Body { get; }
    bool HighTierCaseUnlocked { get; }
    IReadOnlyList<MaterialUnit> Materials { get; }
    string ObjectName { get; }
}

internal enum RepairPublicationState { NotCommitted, Committed, Unknown }
internal interface IMachineRepairCommand
{
    bool Commit();
    RepairPublicationState Inspect();
}

// This seam varies between native game integration and an isolated replay of this exact coordinator.
internal interface IMachineRepairAdapter
{
    bool SessionCurrent { get; }
    string Locale { get; }
    RepairContext? ReadContext(string family);
    IRepairFacts Capture(RepairContext context);
    IMachineRepairCommand CreateCommand(IRepairFacts facts, RepairPlan plan, Func<bool> active);
    bool TryRunCommand(Action action);
    string Text(string key, params object[] args);
    string Label(string key, params object[] args);
    string MaterialName(string id);
    void Notify(string key);
    void ReturnSource(string family, long epoch);
    void Report(string phase, RepairContext? context, Exception error);
}

internal enum RepairOutcome { Rejected, Stale, Committed, Failed }

// One admitted session owns this runtime. It owns quotes/commands, never a second inventory.
internal sealed class MachineRepairRuntime
{
    internal sealed class PreviewToken
    {
        internal readonly MachineRepairRuntime Owner;
        internal readonly IRepairFacts Facts;
        internal readonly RepairPlan Plan;
        internal bool Used;
        internal RepairContext Context => Facts.Context;
        internal PreviewToken(MachineRepairRuntime owner, IRepairFacts facts, RepairPlan plan)
        { Owner = owner; Facts = facts; Plan = plan; }
    }
    internal sealed class View
    {
        internal readonly PreviewToken? Token;
        internal readonly string RichText, Status, ObjectName, FullText, Heading, Outcome, Locale;
        internal readonly bool Allowed;
        internal View(PreviewToken? token, MachineRepairDisplay display, string objectName,
            string fullText, string heading, string outcome, string locale)
        { Token = token; RichText = display.RichText; Status = display.Status; Allowed = display.Allowed;
            ObjectName = objectName; FullText = fullText; Heading = heading; Outcome = outcome; Locale = locale; }
    }

    private readonly IMachineRepairAdapter adapter;
    private readonly Action<MachineRepairRuntime>? retainUnresolved;
    private readonly Dictionary<string, View> cached = new Dictionary<string, View>(StringComparer.Ordinal);
    private bool retired, faulted, feedbackFailed;
    private View? unavailable;
    private IMachineRepairCommand? pending;
    private RepairContext? pendingContext;
    internal MachineRepairRuntime(IMachineRepairAdapter adapter, Action<MachineRepairRuntime>? retainUnresolved = null)
    { this.adapter = adapter; this.retainUnresolved = retainUnresolved; }
    internal bool HasUnresolvedPublication => pending != null;

    internal void Retire()
    {
        retired = true;
        cached.Clear(); unavailable = null;
        // A retained unresolved command remains inspectable, but can never execute again.
    }

    internal void OpenPreview(string family)
    {
        if (retired) return;
        if (pending != null) RecoverPending();
        if (pending != null) return;
        faulted = false; feedbackFailed = false; cached.Remove(family); unavailable = null;
    }

    internal View GetPreview(string family)
    {
        if (retired || faulted || pending != null) return Unavailable();
        RepairContext? context = null;
        try
        {
            context = adapter.ReadContext(family);
            if (context == null) return Unavailable();
            if (cached.TryGetValue(family, out var prior) && prior.Token != null && !prior.Token.Used &&
                prior.Token.Context.Same(context) && prior.Locale == adapter.Locale) return prior;
            var facts = adapter.Capture(context);
            var kind = family == "motherboard" ? MachineBodyKind.Motherboard : MachineBodyKind.Case;
            var plan = MachineRepair.Quote(kind, facts.Body, facts.HighTierCaseUnlocked, facts.Materials);
            var view = Build(new PreviewToken(this, facts, plan));
            cached[family] = view;
            return view;
        }
        catch (Exception error)
        {
            faulted = true;
            adapter.Report("preview", context, error);
            return Unavailable();
        }
    }

    internal RepairOutcome Confirm(PreviewToken? token)
    {
        if (retired || token == null || !ReferenceEquals(token.Owner, this) || token.Used) return RepairOutcome.Rejected;
        if (faulted || pending != null) return RepairOutcome.Failed;
        if (!token.Plan.Allowed)
        { Feedback(RefusalKey(token.Plan.Refusal)); return RepairOutcome.Rejected; }
        IMachineRepairCommand? command = null;
        var committed = false;
        try
        {
            command = adapter.CreateCommand(token.Facts, token.Plan, () => !retired && !faulted);
            var started = adapter.TryRunCommand(() =>
            {
                token.Used = true;
                committed = command.Commit();
            });
            if (!started) return RepairOutcome.Rejected;
        }
        catch (Exception error)
        {
            var state = RepairPublicationState.NotCommitted;
            try { if (command != null) state = command.Inspect(); }
            catch (Exception inspection) { state = RepairPublicationState.Unknown; error = new AggregateException(error, inspection); }
            committed = state == RepairPublicationState.Committed;
            if (!committed) faulted = true;
            if (state == RepairPublicationState.Unknown)
            { pending = command; pendingContext = token.Context; retainUnresolved?.Invoke(this); }
            adapter.Report(committed ? "post-commit" : "commit", token.Context, error);
            if (!committed) return RepairOutcome.Failed;
        }
        cached.Remove(token.Context.Family);
        if (!committed) { Feedback("repair_unavailable"); return RepairOutcome.Stale; }
        // Feedback and optional return are separate from the confirmed material/custody transaction.
        Feedback("repair_complete");
        if (!retired)
        {
            try { if (adapter.SessionCurrent) adapter.ReturnSource(token.Context.Family, token.Context.Epoch); }
            catch (Exception error) { adapter.Report("auto-return", token.Context, error); }
        }
        return RepairOutcome.Committed;
    }

    // Explicit reopen/save/lifecycle owners may inspect the same attempt. This never replays Commit.
    internal RepairPublicationState RecoverPending()
    {
        if (pending == null) return RepairPublicationState.NotCommitted;
        RepairPublicationState result;
        try { result = pending.Inspect(); }
        catch { return RepairPublicationState.Unknown; } // The original boundary already diagnosed this retained attempt.
        if (result != RepairPublicationState.Unknown)
        { pending = null; pendingContext = null; faulted = true; cached.Clear(); }
        return result;
    }

    private void Feedback(string key)
    {
        if (retired || feedbackFailed) return;
        try { if (adapter.SessionCurrent) adapter.Notify(key); }
        catch (Exception error) { feedbackFailed = true; adapter.Report("feedback", null, error); }
    }

    private View Build(PreviewToken token)
    {
        var plan = token.Plan;
        var materialLines = new List<RepairMaterialLine>();
        var full = new List<string>();
        var heading = plan.Materials.Count > 0 ? adapter.Text("repair_header", plan.IntactValue) : "";
        if (heading.Length > 0) full.Add(heading);
        foreach (var material in plan.Materials)
        {
            var name = adapter.MaterialName(material.Id);
            materialLines.Add(new RepairMaterialLine(name, adapter.Label("required_owned", material.Required, material.Owned)));
            full.Add(name + " " + material.Required + "/" + material.Owned);
        }
        var outcome = adapter.Text(plan.Allowed ? "repair_ready" : RefusalKey(plan.Refusal));
        full.Add(outcome);
        var fullText = string.Join("\n", full);
        var input = new MachineRepairInput(token.Facts.ObjectName, heading, outcome, fullText, plan.Allowed,
            materialLines, Labels());
        return new View(token, MachineRepairPresentation.Build(input), token.Facts.ObjectName,
            fullText, heading, outcome, adapter.Locale);
    }

    private View Unavailable()
    {
        if (unavailable != null && unavailable.Locale == adapter.Locale) return unavailable;
        var text = adapter.Text("repair_unavailable");
        var input = new MachineRepairInput("", "", text, text, false, Array.Empty<RepairMaterialLine>(), Labels());
        return unavailable = new View(null, MachineRepairPresentation.Build(input), "", text, "", text, adapter.Locale);
    }

    private RepairLabels Labels() => new RepairLabels(adapter.Label("object"), adapter.Label("materials"),
        adapter.Label("cost"), adapter.Label("result"), adapter.Label("notes"), adapter.Label("none"));

    internal static string RefusalKey(RepairRefusal reason) => reason switch
    {
        RepairRefusal.NeedBody => "repair_need_body", RepairRefusal.SplitFirst => "repair_split_first",
        RepairRefusal.AlreadyIntact => "repair_already_intact", RepairRefusal.HighTier => "repair_high_tier",
        RepairRefusal.MissingMaterials => "repair_missing_materials", _ => "repair_unavailable"
    };
}
