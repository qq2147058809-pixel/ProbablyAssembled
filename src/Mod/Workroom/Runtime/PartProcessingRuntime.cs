using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Workroom;
using PCExpansion.Presentation.Workroom;

namespace PCExpansion;

internal sealed class PartProcessingContext
{
    internal readonly object Owner;
    internal readonly string? Run;
    internal readonly int Slot, Cash;
    internal readonly long Epoch, Revision, BenefitsRevision;
    internal readonly string SourceId, Locale;
    internal PartProcessingContext(object owner, string? run, int slot, long epoch, long revision,
        long benefitsRevision, string sourceId, int cash, string locale)
    { Owner = owner; Run = run; Slot = slot; Epoch = epoch; Revision = revision;
        BenefitsRevision = benefitsRevision; SourceId = sourceId; Cash = cash; Locale = locale; }
    internal bool Same(PartProcessingContext other) => ReferenceEquals(Owner, other.Owner) && Run == other.Run &&
        Slot == other.Slot && Epoch == other.Epoch && Revision == other.Revision &&
        BenefitsRevision == other.BenefitsRevision && SourceId == other.SourceId && Cash == other.Cash && Locale == other.Locale;
}
internal interface IPartProcessingFacts
{
    PartProcessingContext Context { get; }
    PartTargetFacts Target { get; }
    IReadOnlyList<PartMaterialQuote> Quotes { get; }
    IReadOnlyList<MaterialUnit> Materials { get; }
    int RecoveryPercent { get; }
    string ObjectName { get; }
}
internal interface IPartProcessingSeal { IPartProcessingFacts Facts { get; } }
internal interface IPartProcessingCommand
{
    bool Commit();
    RepairPublicationState Inspect();
}
internal interface IPartProcessingAdapter
{
    string Locale { get; }
    bool RecoverOthers();
    PartProcessingContext? ReadContext();
    bool IsCurrent(PartProcessingContext context);
    bool IsCurrentAfterCommit(PartProcessingContext context);
    IPartProcessingFacts Capture(PartProcessingContext context, PartProcessingMode mode);
    IPartProcessingSeal Seal(IPartProcessingFacts facts);
    bool SealCurrent(IPartProcessingSeal seal, bool exact);
    IPartProcessingCommand CreateCommand(IPartProcessingFacts facts, PartProcessingPlan plan,
        Func<bool> active, IPartProcessingSeal? seal);
    bool TryRunCommand(object lease, Action action);
    string Text(string key, params object[] args);
    string Label(string key, params object[] args);
    string MaterialName(string id);
    void Notify(string key);
    RepairReturnOutcome ReturnSource(PartProcessingContext context);
    void NotifyRepair(RepairReturnOutcome returned, bool collectible);
    void Report(string phase, Exception error);
}
internal enum RepairReturnOutcome { Disabled, Returned, Full, Unavailable }
internal enum PartProcessingOutcome { Rejected, Stale, Committed, Failed, Unknown, CommittedWithWarning }

// Quotes and confirmations belong to this driver instance. UI replacement only
// revokes display tokens; it cannot discard an unresolved publication command.
internal sealed class PartProcessingRuntime
{
    internal sealed class PreviewToken
    {
        internal readonly PartProcessingRuntime Owner;
        internal readonly long Generation;
        internal readonly PartProcessingMode Mode;
        internal readonly IPartProcessingFacts Facts;
        internal readonly PartProcessingPlan Plan;
        internal bool Used;
        internal PreviewToken(PartProcessingRuntime owner, long generation, PartProcessingMode mode,
            IPartProcessingFacts facts, PartProcessingPlan plan)
        { Owner = owner; Generation = generation; Mode = mode; Facts = facts; Plan = plan; }
    }
    internal sealed class DiscardConfirmation
    {
        internal readonly PreviewToken Token;
        internal readonly IPartProcessingSeal Seal;
        internal DiscardConfirmation(PreviewToken token, IPartProcessingSeal seal) { Token = token; Seal = seal; }
    }
    internal sealed class View
    {
        internal readonly PreviewToken? Token;
        internal readonly bool Allowed;
        internal readonly string RichText, Status, FullText, Heading, Outcome, ObjectName, Locale;
        internal readonly long? CashFee;
        internal readonly long Cash;
        internal View(PreviewToken? token, MachineRepairDisplay display, string full, string heading,
            string outcome, string objectName, string locale, long? fee, long cash)
        { Token = token; Allowed = display.Allowed; RichText = display.RichText; Status = display.Status;
            FullText = full; Heading = heading; Outcome = outcome; ObjectName = objectName; Locale = locale; CashFee = fee; Cash = cash; }
    }
    private readonly IPartProcessingAdapter adapter;
    private readonly Dictionary<PartProcessingMode, View> views = new();
    private long generation;
    private bool faulted, executing, quoting;
    private IPartProcessingCommand? pending;
    private object? operation;
    internal bool OwnsOperation(object lease) => executing && pending == null && ReferenceEquals(operation, lease);
    private View? unavailable;
    private string unavailableKey = "";
    internal PartProcessingRuntime(IPartProcessingAdapter adapter) { this.adapter = adapter; }
    internal bool Pending => executing || pending != null;
    internal bool InProgress => executing;

    internal void ResetPreviews() { generation++; views.Clear(); unavailable = null; }
    internal void OpenPreview(PartProcessingMode mode)
    {
        if (executing) return;
        if (quoting) { ResetPreviews(); return; }
        if (!adapter.RecoverOthers() || !RecoverPending()) return;
        ResetPreviews(); faulted = false;
    }
    internal View GetPreview(PartProcessingMode mode)
    {
        if (Pending) return Unavailable("processing_cash_recovery");
        if (faulted || quoting) return Unavailable("processing_unavailable");
        var ticket = generation;
        quoting = true;
        try
        {
            var context = adapter.ReadContext();
            if (context == null || ticket != generation) return Unavailable("processing_unavailable");
            if (views.TryGetValue(mode, out var prior) && prior.Token != null && !prior.Token.Used &&
                prior.Token.Generation == ticket && prior.Token.Facts.Context.Same(context)) return prior;
            var facts = adapter.Capture(context, mode);
            if (ticket != generation || Pending || !adapter.IsCurrent(context)) return Unavailable("processing_unavailable");
            var plan = Quote(mode, facts);
            var view = Build(new PreviewToken(this, ticket, mode, facts, plan));
            if (ticket != generation || Pending || !adapter.IsCurrent(context)) return Unavailable("processing_unavailable");
            views[mode] = view;
            return view;
        }
        catch (Exception error) { if (ticket == generation) faulted = true; Report("preview", error); return Unavailable("processing_unavailable"); }
        finally { quoting = false; }
    }
    private static PartProcessingPlan Quote(PartProcessingMode mode, IPartProcessingFacts facts) =>
        PartProcessing.Quote(mode, facts.Target, facts.Quotes, facts.Materials, facts.Context.Cash, facts.RecoveryPercent);
    private bool Owns(PreviewToken? token) => token != null && ReferenceEquals(token.Owner, this) &&
        token.Generation == generation && !token.Used;

    internal DiscardConfirmation? PrepareDiscard(PreviewToken? token)
    {
        if (Pending || !Owns(token) || token!.Mode != PartProcessingMode.Discard || !token.Plan.Allowed) return null;
        executing = true;
        try
        {
            if (!adapter.IsCurrent(token.Facts.Context)) return null;
            return new DiscardConfirmation(token, adapter.Seal(token.Facts));
        }
        catch (Exception error) { faulted = true; Report("discard-preview", error); Feedback("processing_unavailable"); return null; }
        finally { executing = false; }
    }
    internal bool IsDiscardPending(DiscardConfirmation confirmation) =>
        Owns(confirmation.Token) && adapter.SealCurrent(confirmation.Seal, false);
    internal PartProcessingOutcome ConfirmDiscard(DiscardConfirmation confirmation)
    {
        if (Pending || !Owns(confirmation.Token))
        { Feedback("processing_discard_changed"); return PartProcessingOutcome.Stale; }
        var result = Execute(confirmation.Token, confirmation.Seal);
        if (result == PartProcessingOutcome.Stale) Feedback("processing_discard_changed");
        return result;
    }

    internal PartProcessingOutcome Confirm(PreviewToken? token)
    {
        if (token?.Mode == PartProcessingMode.Discard)
        { Feedback("processing_discard_confirm_required"); return PartProcessingOutcome.Rejected; }
        return Execute(token, null);
    }
    private PartProcessingOutcome Execute(PreviewToken? token, IPartProcessingSeal? seal)
    {
        if (Pending || faulted || !Owns(token)) return PartProcessingOutcome.Rejected;
        if (!token!.Plan.Allowed) { Feedback(token.Plan.Refusal); return PartProcessingOutcome.Rejected; }
        executing = true;
        var result = PartProcessingOutcome.Failed;
        var executionFailed = false;
        IPartProcessingCommand? command = null;
        try
        {
            if (!adapter.RecoverOthers() || !adapter.IsCurrent(token.Facts.Context)) return PartProcessingOutcome.Stale;
            var facts = token.Facts; var plan = token.Plan;
            if (seal != null)
            {
                if (!adapter.SealCurrent(seal, true)) return PartProcessingOutcome.Stale;
                // All five native prices are read again at the destructive boundary.
                facts = adapter.Capture(token.Facts.Context, PartProcessingMode.Discard);
                plan = Quote(PartProcessingMode.Discard, facts);
                if (!plan.Allowed) { Feedback(plan.Refusal); return PartProcessingOutcome.Rejected; }
            }
            command = adapter.CreateCommand(facts, plan, () => token.Generation == generation, seal);
            operation = new object();
            var started = adapter.TryRunCommand(operation, () =>
            {
                token.Used = true; pending = command;
                command.Commit();
            });
            if (!started) return PartProcessingOutcome.Rejected;
        }
        catch (Exception error) { executionFailed = true; Report("execute", error); }
        finally { operation = null; executing = false; views.Remove(token.Mode); }
        if (pending != null)
        {
            try
            {
                var state = pending.Inspect();
                if (state == RepairPublicationState.Unknown) result = PartProcessingOutcome.Unknown;
                else
                {
                    pending = null;
                    result = state == RepairPublicationState.Committed ? PartProcessingOutcome.Committed :
                        executionFailed ? PartProcessingOutcome.Failed : PartProcessingOutcome.Stale;
                }
            }
            catch (Exception error) { result = PartProcessingOutcome.Unknown; Report("inspect", error); }
        }
        pending = null;
        if (result == PartProcessingOutcome.Committed)
        {
            var context = token.Facts.Context;
            if (!adapter.IsCurrentAfterCommit(context)) return result;
            if (token.Mode == PartProcessingMode.Discard) Feedback("processing_discarded");
            else
            {
                var collectible = token.Facts.Target.CollectionTypeId.Length != 0;
                var returned = executionFailed && collectible ? RepairReturnOutcome.Unavailable : adapter.ReturnSource(context);
                if (returned == RepairReturnOutcome.Unavailable) result = PartProcessingOutcome.CommittedWithWarning;
                if (adapter.IsCurrentAfterCommit(context))
                {
                    if (result == PartProcessingOutcome.CommittedWithWarning) Feedback("processing_repaired_with_warning");
                    else OperationNotices.Feedback(() => adapter.NotifyRepair(returned, collectible));
                }
            }
        }
        else if (result is PartProcessingOutcome.Failed or PartProcessingOutcome.Unknown) faulted = true;
        return result;
    }
    internal bool RecoverPending() => !executing;
    private void Feedback(string key)
    => OperationNotices.Feedback(() => adapter.Notify(key));
    private void Report(string phase, Exception error)
    => adapter.Report(phase, error);
    private View Unavailable(string key)
    {
        if (unavailable != null && unavailableKey == key && unavailable.Locale == adapter.Locale) return unavailable;
        unavailableKey = key;
        return unavailable = Display(null, "", "", adapter.Text(key), adapter.Text(key), false, Array.Empty<RepairMaterialLine>(), null, 0);
    }
    private View Build(PreviewToken token)
    {
        var facts = token.Facts; var plan = token.Plan;
        var lines = new List<string>(); var materials = new List<RepairMaterialLine>(); var heading = "";
        if (plan.Materials.Count != 0)
        {
            long total = 0;
            foreach (var requirement in plan.Materials)
            {
                var quote = facts.Quotes.Single(value => value.Id == requirement.Id);
                total = checked(total + quote.Value * requirement.Required);
                var name = adapter.MaterialName(requirement.Id);
                materials.Add(new RepairMaterialLine(name, adapter.Label("required_owned", requirement.Required, requirement.Owned) +
                    " · " + adapter.Label("unit_value", quote.Value)));
                lines.Add(adapter.Text("processing_repair_material", name, requirement.Required, requirement.Owned, quote.Value));
            }
            heading = adapter.Text("processing_repair_header", plan.IntactValue, total);
        }
        var outcome = !plan.Allowed ? adapter.Text(plan.Refusal) : token.Mode == PartProcessingMode.Discard
            ? adapter.Text("processing_discard_preview", facts.ObjectName) :
            adapter.Text("processing_repair_ready");
        var full = string.Join("\n", new[] { heading }.Where(value => value.Length != 0).Concat(lines).Concat(outcome.Length == 0 ? Array.Empty<string>() : new[] { outcome }));
        return Display(token, facts.ObjectName, heading, outcome, full, plan.Allowed, materials, null, facts.Context.Cash);
    }
    private View Display(PreviewToken? token, string name, string heading, string outcome, string full, bool allowed,
        IReadOnlyList<RepairMaterialLine> materials, long? fee, long cash)
    {
        var labels = new RepairLabels(adapter.Label("object"), adapter.Label("materials"), adapter.Label("cost"),
            adapter.Label("result"), adapter.Label("notes"), adapter.Label("none"));
        var display = MachineRepairPresentation.Build(new MachineRepairInput(name, heading, outcome, full, allowed, materials, labels));
        return new View(token, display, full, heading, outcome, name, adapter.Locale, fee, cash);
    }
}
