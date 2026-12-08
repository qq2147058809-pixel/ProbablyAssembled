using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Benchmark;
using PCExpansion.Logic.Workroom;
using PCExpansion.Presentation.Workroom;

namespace PCExpansion;

internal sealed class MachineAssemblyAdapter : IMachineAssemblyAdapter
{
    private readonly WorkroomDriver driver;
    internal MachineAssemblyAdapter(WorkroomDriver driver) { this.driver = driver; }
    public bool RecoverOthers() => driver.PartProcessing.RecoverPending() &&
        driver.Recycling.RecoverPending() && driver.ComponentAssembly.RecoverPending();
    public MachineAssemblyContext? ReadContext(string family, long epoch)
    {
        var owner = NativeGameAccess.ExistingStore;
        var state = driver.Storage.State;
        if (!driver.Enabled || !state.Ready || state.Epoch != epoch || owner == null ||
            !driver.Storage.SessionMatches(owner) || driver.Storage.CandidateCleanupPending) return null;
        return new MachineAssemblyContext(owner, owner.runID, owner.saveSlotId, epoch, state.Revision, family, LanguageText.LocaleCode);
    }
    private bool SessionCurrent(MachineAssemblyContext context) =>
        ReferenceEquals(WorkroomDriver.Current, driver) &&
        ReferenceEquals(NativeGameAccess.ExistingStore, context.Owner) && context.Owner is PlayerStore owner &&
        owner.runID == context.Run && owner.saveSlotId == context.Slot &&
        driver.Storage.SessionMatches(owner) && driver.Storage.State.Epoch == context.Epoch;
    public bool IsCurrent(MachineAssemblyContext context) => driver.Enabled && SessionCurrent(context) && driver.Storage.State.Ready &&
        driver.Storage.State.Revision == context.Revision && LanguageText.LocaleCode == context.Locale && !driver.Storage.CandidateCleanupPending;

    private sealed class Facts : IMachineAssemblyFacts
    {
        public MachineAssemblyContext Context { get; }
        public MachineAssemblyInput Input { get; }
        internal readonly WorkroomStorageState.Record[] Sources;
        internal readonly WorkroomStorageState.Record? Body;
        internal readonly WorkroomMachineAssembly.MachineInfo? Draft;
        // Owned by this preview ticket and its exact captured sources until confirmation.
        internal BenchmarkReport? DraftReport;
        internal Facts(MachineAssemblyContext context, MachineAssemblyInput input, WorkroomStorageState.Record[] sources,
            WorkroomStorageState.Record? body, WorkroomMachineAssembly.MachineInfo? draft)
        { Context = context; Input = input; Sources = sources; Body = body; Draft = draft; }
    }
    public IMachineAssemblyFacts? Capture(MachineAssemblyContext context)
    {
        if (!IsCurrent(context)) return null;
        var sources = WorkroomMachineAssembly.Slots(context.Family).Select(driver.Storage.State.FindSlot)
            .Where(record => record != null).Select(record => record!).ToArray();
        var facts = CaptureSources(context, sources);
        return SourcesCurrent(facts) ? facts : null;
    }
    private static Facts CaptureSources(MachineAssemblyContext context, WorkroomStorageState.Record[] sources)
    {
        var body = sources.FirstOrDefault(record => record.Slot == MachineLayout.MainSlot(context.Family));
        var validBody = body != null && WorkroomMachineAssembly.IsBody(context.Family, body.Item);
        var bare = validBody && WorkroomMachineAssembly.Bare(body!.Item);
        var tier = validBody ? ComponentCatalog.Find(body!.Item.Identifier)!.Tier : 0;
        var parts = sources.Where(record => !ReferenceEquals(record, body)).ToArray();
        var staged = new List<MachineSlotFacts>();
        foreach (var part in parts)
            foreach (var kind in MachineLayout.Kinds(context.Family))
                for (var index = 0; index < MachineLayout.Count(context.Family, kind, 5); index++)
                    if (part.Slot == MachineLayout.Slot(context.Family, kind, index))
                        staged.Add(new MachineSlotFacts(kind, index, WorkroomMachineAssembly.Matches(kind, part.Item))
                        { WrongPlatform = WorkroomMachineAssembly.WrongPlatform(body?.Item, part.Item) });
        var node = validBody ? body!.Item.Nodes[0] : null;
        var input = new MachineAssemblyInput(context.Family, body != null, validBody, bare, node?.Machine != null,
            validBody && WorkroomMachineAssembly.Sealed(body!.Item), tier, node?.SlotItems.Count ?? 0, staged);
        var draft = bare && !staged.Any(part => part.WrongPlatform) ? WorkroomMachineAssembly.CreateDraft(context.Family, body!.Item, parts) : null;
        return new Facts(context, input, sources, body, draft);
    }
    private bool SourcesCurrent(Facts facts)
    {
        if (!IsCurrent(facts.Context)) return false;
        var actual = WorkroomMachineAssembly.Slots(facts.Context.Family).Select(driver.Storage.State.FindSlot)
            .Where(record => record != null).Select(record => record!).ToArray();
        return actual.Length == facts.Sources.Length && facts.Sources.Select((expected, index) =>
            ReferenceEquals(expected, actual[index])).All(same => same);
    }
    private static List<WorkroomStorageState.Record> Remainders(Facts facts)
    {
        var ids = new HashSet<string>(facts.Sources.Select(record => record.Id), StringComparer.Ordinal);
        return (WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).State.Items.Where(record => !ids.Contains(record.Id)).ToList();
    }
    public bool Fits(IMachineAssemblyFacts facts, MachineAssemblyPlan plan)
    {
        var value = (Facts)facts;
        if (value.Body == null) return false;
        if (plan.Mode == MachineAssemblyMode.Disassemble && !plan.OpenBox) return true;
        var outputs = plan.Mode == MachineAssemblyMode.Assemble ? new[] { value.Body.Item } : value.Body.Item.Nodes[0].SlotItems.ToArray();
        return WorkroomStorageState.PlaceAll(Remainders(value), outputs.Select(item => new WorkroomStorageState.Record { Item = item }));
    }
    public MachineAssemblyText Display(IMachineAssemblyFacts facts)
    {
        var value = (Facts)facts;
        var body = value.Body?.Item;
        var summary = ""; var detection = "";
        if (body == null) summary = WorkroomMachineAssembly.Text("need_body", Text(value.Context.Family + "_body"));
        else if (value.Input.Sealed) summary = Text("sealed_hint");
        else if (body.Nodes[0].Machine is { } info)
        {
            var assessment = WorkroomMachineAssembly.Assess(info);
            summary = WorkroomMachineAssembly.Text("stored_summary", info.Parts.Count,
                WorkroomMachineAssembly.Value(info), ConfigurationQuote(info, assessment));
            detection = WorkroomMachineAssembly.DetectionText(assessment);
            if (info.Kind == WorkroomMachineAssembly.Case) detection += "\n" + MachineBenchmark.Describe(info, assessment, false);
        }
        else if (body.Nodes[0].SlotItems.Count > 0) summary = WorkroomMachineAssembly.Text("crate_hint", body.Nodes[0].SlotItems.Count);
        else if (value.Draft != null)
        {
            var assessment = WorkroomMachineAssembly.AssessDraft(value.Draft);
            summary = WorkroomMachineAssembly.Text("staged_summary", value.Draft.Parts.Count,
                MachineAssembly.Value(body.Value, value.Draft.Parts.Select(part => part.Item.Value)),
                ConfigurationQuote(value.Draft, assessment));
            detection = WorkroomMachineAssembly.DetectionText(assessment);
            if (ComponentCatalog.AmdEnabled && value.Draft.Kind == WorkroomMachineAssembly.Case && assessment.Complete)
            {
                value.DraftReport ??= MachineBenchmarkRecord.Estimate(value.Draft, assessment);
                if (value.DraftReport.Result.Workloads is { Limits: { } limits } scores)
                    detection += "\n" + MachineBenchmark.DescribeWorkloads(scores, limits);
            }
        }
        return new MachineAssemblyText(WorkroomPanelSkin.Text("summary"), summary, detection, "");
    }
    private static long ConfigurationQuote(WorkroomMachineAssembly.MachineInfo info, WorkroomMachineAssembly.Assessment assessment)
    {
        var value = WorkroomMachineAssembly.SaleValue(info);
        if (info.Kind != WorkroomMachineAssembly.Case || !assessment.Complete) return value;
        var label = MachineAssessment.Label(assessment.Parts.Select(part => new MachinePartFacts(
            WorkroomMachineAssembly.KindForTag(part.TypeTag), part.Tier, part.Broken)),
            ComponentCatalog.All.Where(type => !type.IsCase).Select(type => WorkroomMachineAssembly.KindForTag(type.Tag)));
        return MachineAssessment.ApplyBonus(value, MachineAssessment.BonusPercent(label));
    }
    public IMachineAssemblyCommand CreateCommand(IMachineAssemblyFacts facts, MachineAssemblyPlan plan, Func<bool> active) =>
        new Command(this, (Facts)facts, plan, active);
    public bool TryRunCommand(object lease, Action action) => driver.Storage.TryRunMachineCommand(driver.MachineAssembly, lease, action);

    private sealed class Command : IMachineAssemblyCommand
    {
        private readonly MachineAssemblyAdapter adapter;
        private readonly Facts facts;
        private readonly MachineAssemblyPlan plan;
        private readonly Func<bool> active;
        private FormalStoragePublication? proof;
        private bool attempted;
        public string Refusal { get; private set; } = "wrong_slot";
        internal Command(MachineAssemblyAdapter adapter, Facts facts, MachineAssemblyPlan plan, Func<bool> active)
        { this.adapter = adapter; this.facts = facts; this.plan = plan; this.active = active; }
        private bool Current() => active() && adapter.SourcesCurrent(facts);
        private bool NativeCurrent() => active() && adapter.IsCurrent(facts.Context);
        public bool Commit()
        {
            if (attempted) throw new InvalidOperationException("机器命令不能重放。");
            attempted = true;
            if (!Current()) return false;
            var body = facts.Body ?? throw new InvalidOperationException("机器命令缺少本体。");
            var next = Remainders(facts);
            if (plan.Mode == MachineAssemblyMode.Assemble)
            {
                var draft = facts.Draft ?? throw new InvalidOperationException("机器命令缺少组成。");
                var result = MachineSnapshot.Assemble(body.Item, draft, NativeCurrent, facts.DraftReport);
                if (result == null || !Current()) return false;
                if (!WorkroomStorageState.PlaceAll(next, new[] { WorkroomStorageState.Copy(body, "room", "", result) }))
                { Refusal = "full"; return false; }
            }
            else if (!plan.OpenBox)
            {
                var info = body.Item.Nodes[0].Machine ?? throw new InvalidOperationException("机器命令缺少保存组成。");
                // These are the original saved snapshots, including native identity,
                // custom values, composition and unknown fields. Nothing is recreated.
                next.Add(WorkroomStorageState.Copy(body, "slot", MachineLayout.MainSlot(facts.Context.Family), info.Body));
                next.AddRange(info.Parts.Select(part => new WorkroomStorageState.Record {
                    Place = "slot", Slot = MachineLayout.Slot(facts.Context.Family, part.Kind, part.Index), Item = part.Item }));
            }
            else
            {
                // Place the already owned fixed contents before constructing an empty shell.
                if (!WorkroomStorageState.PlaceAll(next, body.Item.Nodes[0].SlotItems.Select(item => new WorkroomStorageState.Record { Item = item })))
                { Refusal = "full"; return false; }
                var empty = MachineSnapshot.EmptyCrate(body.Item, NativeCurrent);
                if (empty == null || !Current()) return false;
                next.Add(WorkroomStorageState.Copy(body, "slot", MachineLayout.MainSlot(facts.Context.Family), empty));
            }
            if (!Current()) return false;
            // Record IDs are now final. Reparent owned collections and mark the
            // existing box receipt in the same after image as the physical outputs.
            var ledger = CollectionStateCodec.Rebind(adapter.driver.Storage.State.Collection, next);
            if (plan.OpenBox) CollectionAcquisition.OpenBox(ledger, body.Item);
            proof = adapter.driver.Storage.PrepareExternalCollectionReplacement(next, ledger, facts.Context.Epoch, facts.Context.Revision);
            if (!NativeCurrent()) return false;
            adapter.driver.Storage.ApplyExternalPublication(proof);
            BusinessRuntime.Wake();
            return true;
        }
        public RepairPublicationState Inspect()
        {
            if (proof == null) return RepairPublicationState.NotCommitted;
            if (!adapter.SessionCurrent(facts.Context)) return RepairPublicationState.Unknown;
            var state = adapter.driver.Storage.InspectForwardPublication(proof);
            return state == CashRepairOutcome.Committed ? RepairPublicationState.Committed :
                state == CashRepairOutcome.NotCommitted ? RepairPublicationState.NotCommitted : RepairPublicationState.Unknown;
        }
    }
    public string Text(string key) => key == "unavailable" ? WorkroomComponentTemplates.Text(key) : WorkroomMachineAssembly.Text(key);
    public void Notify(string key) { driver.Storage.NotifyText(Text(key)); driver.RoomAudio.Notice(key); }
    public void Report(string phase, Exception error) => Core.Log?.Warning("主板/机箱处理 " + phase + "：" + error);
}
