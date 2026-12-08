using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PCExpansion.Logic.Workroom;
using PCExpansion.Presentation.Workroom;

namespace PCExpansion;

internal sealed class ComponentAssemblyAdapter : IComponentAssemblyAdapter
{
    private readonly WorkroomDriver driver;
    internal ComponentAssemblyAdapter(WorkroomDriver driver) { this.driver = driver; }
    public bool RecoverOthers() => driver.PartProcessing.RecoverPending() && driver.Recycling.RecoverPending() && driver.MachineAssembly.RecoverPending();
    public ComponentAssemblyContext? ReadContext(ComponentAssemblyMode mode, string family, long epoch)
    {
        var state = driver.Storage.State;
        var owner = NativeGameAccess.ExistingStore;
        if (!driver.Enabled || !state.Ready || state.Epoch != epoch || owner == null ||
            !driver.Storage.SessionMatches(owner) || driver.Storage.CandidateCleanupPending) return null;
        return new ComponentAssemblyContext(owner, owner.runID, owner.saveSlotId, epoch, state.Revision, mode, family, LanguageText.LocaleCode);
    }
    private bool SessionCurrent(ComponentAssemblyContext context) =>
        ReferenceEquals(WorkroomDriver.Current, driver) &&
        ReferenceEquals(NativeGameAccess.ExistingStore, context.Owner) && context.Owner is PlayerStore owner &&
        owner.runID == context.Run && owner.saveSlotId == context.Slot &&
        driver.Storage.SessionMatches(owner) && driver.Storage.State.Epoch == context.Epoch;
    public bool IsCurrent(ComponentAssemblyContext context) => driver.Enabled && SessionCurrent(context) && driver.Storage.State.Ready &&
        driver.Storage.State.Revision == context.Revision && LanguageText.LocaleCode == context.Locale && !driver.Storage.CandidateCleanupPending;

    private sealed class Facts : IComponentAssemblyFacts
    {
        public ComponentAssemblyContext Context { get; }
        public ComponentAssemblyInput Input { get; }
        internal readonly WorkroomStorageState.Record[] Sources;
        internal WorkroomItemCodec.Snapshot? Source => Sources.Length == 1 && Context.Mode == ComponentAssemblyMode.Split ? Sources[0].Item : null;
        internal Facts(ComponentAssemblyContext context, ComponentAssemblyInput input, WorkroomStorageState.Record[] sources)
        { Context = context; Input = input; Sources = sources; }
    }
    public IComponentAssemblyFacts? Capture(ComponentAssemblyContext context)
    {
        if (!IsCurrent(context)) return null;
        WorkroomStorageState.Record[] records;
        var key = context.Family;
        var whole = false; var broken = false; var tier = 0;
        WorkroomItemCodec.Snapshot? source = null;
        if (context.Mode == ComponentAssemblyMode.Split)
        {
            var record = driver.Storage.State.FindSlot(WorkroomComponentAssembly.Disassembly);
            records = record == null ? Array.Empty<WorkroomStorageState.Record>() : new[] { record };
            source = records.FirstOrDefault()?.Item;
            if (source != null)
            {
                whole = WorkroomComponentTemplates.TryWhole(source.Identifier, out var family, out tier, out _);
                if (whole) key = family.Key;
                broken = source.Broken;
            }
        }
        else
        {
            var family = WorkroomComponentTemplates.All.FirstOrDefault(value => value.Key == key);
            records = family == null ? Array.Empty<WorkroomStorageState.Record>() :
                WorkroomComponentAssembly.Slots(family, true).Select(WorkroomComponentAssembly.At)
                    .Where(record => record != null).Select(record => record!).ToArray();
        }
        var existing = source?.Nodes.Count == 1 ? source.Nodes[0].Composition : null;
        var parts = context.Mode == ComponentAssemblyMode.Split ?
            existing?.Select(part => ComponentFacts.Part(part)).ToArray() ?? Array.Empty<ComponentPartFacts>() :
            records.Select(record => ComponentFacts.Part(record.Item, record.Slot)).ToArray();
        long residual = 0, baseline = 0;
        if (source != null && whole && broken && existing == null)
        {
            // 1.3.3's six standard whole prices (including the special PSU defaults) all
            // had an exact 5:1 intact/residual ratio. Saved premium values used that ratio too.
            residual = 1;
            baseline = 5;
            if (source.Nodes.Count == 1 && source.Nodes[0].State.TryGetValue(ComponentItemDefinitions.SplitBudgetTag, out var budget) &&
                budget["valueEnabled"].BoolValue())
            {
                baseline = long.Parse(budget["internalValueString"].ToString(), CultureInfo.InvariantCulture);
                residual = Math.Max(1, source.Value);
            }
        }
        var node = source?.Nodes.Count == 1 ? source.Nodes[0] : null;
        var input = new ComponentAssemblyInput(context.Mode, key, source != null, whole,
            source != null && CollectionProtection.Contains(source), broken, existing != null,
            source?.Count ?? 0, source?.Nodes.Count ?? 0, node?.SlotItems.Count ?? 0, tier, node?.UniqueId ?? 0,
            source?.Value ?? 0, residual, baseline, node?.DamageSeed, parts, WorkroomComponentTemplates.Prices,
            ComponentCatalog.Find(source?.Identifier)?.Model, node == null || existing != null ? null :
                WorkroomComponentParts.ReadFactorySplit(node, baseline));
        var facts = new Facts(context, input, records);
        return SourcesCurrent(facts) ? facts : null;
    }
    private bool SourcesCurrent(Facts facts)
    {
        if (!IsCurrent(facts.Context)) return false;
        if (facts.Context.Mode == ComponentAssemblyMode.Split)
        {
            var actual = driver.Storage.State.FindSlot(WorkroomComponentAssembly.Disassembly);
            return facts.Sources.Length == 0 ? actual == null :
                actual != null && ReferenceEquals(facts.Sources[0], actual);
        }
        var family = WorkroomComponentTemplates.All.FirstOrDefault(value => value.Key == facts.Context.Family);
        if (family == null) return facts.Sources.Length == 0;
        var actuals = WorkroomComponentAssembly.Slots(family, true).Select(WorkroomComponentAssembly.At)
            .Where(record => record != null).Select(record => record!).ToArray();
        return actuals.Length == facts.Sources.Length && facts.Sources.Select((expected, index) =>
            ReferenceEquals(expected, actuals[index])).All(same => same);
    }
    private static List<WorkroomStorageState.Record> Remainders(Facts facts)
    {
        var ids = new HashSet<string>(facts.Sources.Select(record => record.Id), StringComparer.Ordinal);
        return (WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).State.Items.Where(record => !ids.Contains(record.Id)).ToList();
    }
    public bool Fits(IComponentAssemblyFacts facts, ComponentAssemblyPlan plan)
    {
        var value = (Facts)facts;
        IEnumerable<WorkroomItemCodec.Shape> shapes;
        if (plan.Mode == ComponentAssemblyMode.Split)
            shapes = plan.ExistingComposition ? value.Source!.Nodes[0].Composition!.Select(part => part.Footprint) :
                plan.CreatedParts.Select(part => Shape(part.Definition.Kind == "body" ? part.Definition.Family.BoardWidth : 1,
                    part.Definition.Kind == "body" ? part.Definition.Family.BoardHeight : 1));
        else
        {
            var type = ComponentCatalog.Find(plan.ProductIdentifier)!.Owner;
            shapes = new[] { Shape(type.Width, type.Height) };
        }
        return WorkroomStorageState.PlaceAll(Remainders(value), shapes.Select(shape =>
            new WorkroomStorageState.Record { Item = new WorkroomItemCodec.Snapshot { Footprint = shape } }));
    }
    private static WorkroomItemCodec.Shape Shape(int width, int height) =>
        new() { Width = width, Height = height, Cells = Enumerable.Repeat((byte)1, width * height).ToArray() };
    public ComponentAssemblyText Display(IComponentAssemblyFacts facts, ComponentAssemblyPlan plan)
    {
        var value = (Facts)facts;
        var rows = new List<string>();
        var header = "";
        var capacity = "";
        var summary = "";
        if (plan.Mode == ComponentAssemblyMode.Split && plan.Allowed)
        {
            if (plan.ExistingComposition)
                foreach (var part in value.Source!.Nodes[0].Composition!)
                    rows.Add(WorkroomComponentTemplates.Text("split_row", part.DisplayName,
                        Text(part.Broken ? "broken" : "intact"), part.Value));
            else
                foreach (var part in plan.CreatedParts)
                    rows.Add(WorkroomComponentTemplates.Text("split_row",
                        WorkroomComponentParts.PartName(WorkroomComponentTemplates.Definition(part.Definition.Identifier), part.Broken),
                        Text(part.Broken ? "broken" : "intact"), part.Broken ? ComponentAssembly.BrokenValue(part.Intact) : part.Intact));
            header = WorkroomComponentTemplates.Text("split_header", rows.Count, plan.Value);
        }
        else if (plan.Mode == ComponentAssemblyMode.Assemble)
        {
            var family = WorkroomComponentTemplates.All.FirstOrDefault(template => template.Key == value.Input.Family);
            if (family != null)
            {
                var inputs = value.Input.Parts;
                var hasCore = inputs.Any(part => family.Key == "ram" ? part.Kind == "memory" : family.PerformanceKind(part.Kind));
                var tier = hasCore ? ComponentAssembly.EffectiveTier(inputs) : 0;
                var configuration = tier == 0 ? "—" : tier.ToString();
                var configuredGpu = family.Key == "gpu" && plan.ProductIdentifier.Length != 0;
                var quote = configuredGpu
                    ? ComponentAssembly.GraphicsQuote(inputs) : ComponentAssembly.Value(inputs);
                summary = family.Key == "psu" ? WorkroomComponentTemplates.Text("assembly_power_summary", inputs.Count,
                    family.Kinds.Sum(family.MinCount), quote, configuration) :
                    WorkroomPanelSkin.Text("component_summary", inputs.Count, family.Kinds.Sum(family.MinCount),
                        quote, configuration);
                capacity = WorkroomComponentParts.CapacityText(value.Sources.Select(record => record.Item));
                header = configuredGpu
                    ? ComponentItemText.Name(ComponentCatalog.Find(plan.ProductIdentifier)!)
                    : WorkroomPanelSkin.Text("summary");
            }
        }
        var labels = new RepairLabels(WorkroomPanelSkin.Text("object"), WorkroomPanelSkin.Text("materials"),
            WorkroomPanelSkin.Text("cost"), WorkroomPanelSkin.Text("result"), WorkroomPanelSkin.Text("notes"), WorkroomPanelSkin.Text("none"));
        return new ComponentAssemblyText(value.Source?.DisplayName ?? "", header, summary, capacity,
            plan.Allowed ? "" : Text(plan.Refusal), rows, labels, plan.Allowed, plan.Mode == ComponentAssemblyMode.Split);
    }
    public IComponentAssemblyCommand CreateCommand(IComponentAssemblyFacts facts, ComponentAssemblyPlan plan, Func<bool> active) =>
        new Command(this, (Facts)facts, plan, active);
    public bool TryRunCommand(object lease, Action action) => driver.Storage.TryRunAssemblyCommand(driver.ComponentAssembly, lease, action);
    private sealed class Command : IComponentAssemblyCommand
    {
        private readonly ComponentAssemblyAdapter adapter;
        private readonly Facts facts;
        private readonly ComponentAssemblyPlan plan;
        private readonly Func<bool> active;
        private FormalStoragePublication? proof;
        private bool attempted;
        public string Refusal { get; private set; } = "unavailable";
        internal Command(ComponentAssemblyAdapter adapter, Facts facts, ComponentAssemblyPlan plan, Func<bool> active)
        { this.adapter = adapter; this.facts = facts; this.plan = plan; this.active = active; }
        private bool Current() => active() && adapter.SourcesCurrent(facts);
        private bool NativeCurrent() => active() && adapter.IsCurrent(facts.Context);
        public bool Commit()
        {
            if (attempted) throw new InvalidOperationException("拆装命令不能重放。");
            attempted = true;
            if (!Current()) return false;
            var outputs = new List<WorkroomItemCodec.Snapshot>();
            if (plan.Mode == ComponentAssemblyMode.Split)
            {
                if (plan.ExistingComposition) outputs.AddRange(facts.Source!.Nodes[0].Composition!);
                else
                    foreach (var part in plan.CreatedParts)
                    {
                        var captured = CreateSplitPart(part, facts.Source!);
                        outputs.Add(captured);
                        if (!NativeCurrent()) return false;
                    }
            }
            else
            {
                var assembled = AssembleNative(facts.Sources.Select(record => record.Item).ToList(), plan, NativeCurrent);
                if (assembled == null) return false;
                outputs.Add(assembled);
            }
            if (!Current()) return false;
            if (plan.Mode == ComponentAssemblyMode.Split && !plan.ExistingComposition)
                WorkroomComponentParts.ValidateComposition(outputs);
            var next = Remainders(facts);
            if (!WorkroomStorageState.PlaceAll(next, outputs.Select(item => new WorkroomStorageState.Record { Item = item })))
            { Refusal = "full"; return false; }
            proof = adapter.driver.Storage.PrepareExternalReplacement(next, facts.Context.Epoch, facts.Context.Revision);
            if (!Current()) return false;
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
    private static GameItem CreatePart(PlannedComponentPart part) =>
        ItemSetup.CreateNew(part.Definition.Identifier + (part.Broken ? "_broken" : ""), new PartValues(part.Intact));
    internal static WorkroomItemCodec.Snapshot CreateSplitPart(PlannedComponentPart part, WorkroomItemCodec.Snapshot origin)
    {
        var native = CreatePart(part);
        var candidate = new WorkroomItemCodec.Candidate { Root = native, Nodes = new List<GameItem> { native } };
        try
        {
            if (part.Definition.Kind == "body")
            {
                native.EnableTag(WorkroomComponentParts.OriginTag, false);
                native.state.GetTag(WorkroomComponentParts.OriginTag).SetString(WorkroomJson.Serialize(origin, WorkroomStorageState.JsonOptions));
            }
            return Capture(candidate);
        }
        finally { Destroy(candidate); }
    }
    private static WorkroomItemCodec.Snapshot? AssembleNative(List<WorkroomItemCodec.Snapshot> parts,
        ComponentAssemblyPlan plan, Func<bool> current)
    {
        WorkroomComponentParts.ValidateComposition(parts);
        WorkroomItemCodec.Candidate? board = null, candidate = null;
        try
        {
            board = Restore(parts.First(part => WorkroomComponentTemplates.Definition(part.Identifier).Kind == "body"));
            if (!current()) return null;
            WorkroomItemCodec.Snapshot? origin = null;
            if (board.Root.IsTag(WorkroomComponentParts.OriginTag))
            {
                origin = WorkroomJson.Deserialize<WorkroomItemCodec.Snapshot>(board.Root.state.GetTag(WorkroomComponentParts.OriginTag).valueString,
                    WorkroomStorageState.JsonOptions) ?? throw new InvalidOperationException("来源成品快照缺失。");
                if (!WorkroomComponentTemplates.TryWhole(origin.Identifier, out var family, out _, out _) ||
                    family.Key != WorkroomComponentTemplates.Definition(parts[0].Identifier).Family.Key)
                    throw new InvalidOperationException("来源类别与机体不符。");
                candidate = Restore(origin);
                if (!current()) return null;
                candidate.Root.DisableTag(WorkroomComponentParts.CompositionTag, false);
                ComponentItemDefinitions.ApplyWhole(candidate.Root, plan.ProductIdentifier);
            }
            else
            {
                var native = ItemSetup.CreateNew(plan.ProductIdentifier);
                candidate = new WorkroomItemCodec.Candidate { Root = native, Nodes = new List<GameItem> { native } };
            }
            if (!current()) return null;
            var result = candidate.Root;
            if (result.IsTag(WorkroomComponentParts.FactorySplitTag))
                result.DisableTag(WorkroomComponentParts.FactorySplitTag, false);
            result.EnableTag(WorkroomComponentParts.CompositionTag, false);
            result.state.GetTag(WorkroomComponentParts.CompositionTag).SetString(ItemSnapshotCodec.Encode(parts));
            WorkroomComponentParts.EnsureSeed(result, WorkroomComponentTemplates.Definition(parts[0].Identifier).Family.Key);
            WorkroomComponentParts.RefreshComposition(result);
            if (!current()) return null;
            var captured = Capture(candidate);
            // Outer DTO extensions have no native GameItem representation.
            // Native payload/node equivalence remains owned by the existing codec.
            if (origin != null)
            {
                captured.Extra = (Newtonsoft.Json.Linq.JObject)origin.Extra.DeepClone();
                captured.Footprint.Extra = (Newtonsoft.Json.Linq.JObject)origin.Footprint.Extra.DeepClone();
            }
            return captured;
        }
        finally
        {
            try { if (candidate != null) Destroy(candidate); }
            finally { if (board != null) Destroy(board); }
        }
    }
    private static WorkroomItemCodec.Candidate Restore(WorkroomItemCodec.Snapshot snapshot) => WorkroomItemCodec.Restore(snapshot);
    private static WorkroomItemCodec.Snapshot Capture(WorkroomItemCodec.Candidate candidate)
    {
        var snapshot = WorkroomItemCodec.Capture(candidate.Root, out var nodes);
        candidate.Nodes = nodes;
        return snapshot;
    }
    private static void Destroy(WorkroomItemCodec.Candidate candidate)
    {
        WorkroomItemCodec.Destroy(candidate);
        if ((WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).CandidateCleanupPending) throw new InvalidOperationException("临时拆装实体尚未清理，保留来源。");
    }
    public string Text(string key) => WorkroomComponentTemplates.Text(key);
    public void Notify(string key) => WorkroomComponentAssembly.Notice(driver.RoomAudio, key);
    public void Report(string phase, Exception error) => Core.Log?.Warning("六类子件拆装 " + phase + "：" + error);
}
