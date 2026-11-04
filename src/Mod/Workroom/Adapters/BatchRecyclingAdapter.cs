using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

// Native schema interpretation and candidate construction stay at the Mod boundary.
internal sealed class BatchRecyclingAdapter : IBatchRecyclingAdapter
{
    private readonly WorkroomDriver driver;
    internal BatchRecyclingAdapter(WorkroomDriver driver) { this.driver = driver; }
    internal static int RecoveryPercent
    {
        get
        {
            var effects = WorkroomDriver.Current?.CollectionEffects.Current;
            return (StartingPerks.HasEfficientRecycling() ? 125 : 50) +
                (effects?.Ready == true ? effects.Benefits.RecyclingBonusPercentagePoints : 0);
        }
    }
    public int MaxOutputs => WorkroomStorageState.Columns * WorkroomStorageState.Rows;
    public bool RecoverOthers() => driver.CashRepair.RecoverPending() && driver.PartProcessing.RecoverPending() && driver.ComponentAssembly.RecoverPending() && driver.MachineAssembly.RecoverPending();
    public BatchRecyclingContext? ReadContext(long epoch)
    {
        var state = driver.Storage.State;
        var owner = NativeGameAccess.ExistingStore;
        if (!driver.Enabled || !state.Ready || state.Epoch != epoch || owner == null ||
            !driver.Storage.SessionMatches(owner) || driver.Storage.CandidateCleanupPending) return null;
        return new BatchRecyclingContext(owner, owner.runID, owner.saveSlotId, state.Epoch, state.Revision);
    }
    private bool SessionCurrent(BatchRecyclingContext context) =>
        ReferenceEquals(WorkroomDriver.Current, driver) && driver.Enabled &&
        ReferenceEquals(NativeGameAccess.ExistingStore, context.Owner) && context.Owner is PlayerStore owner &&
        owner.runID == context.Run && owner.saveSlotId == context.Slot &&
        driver.Storage.SessionMatches(owner) && driver.Storage.State.Epoch == context.Epoch;
    public bool IsCurrent(BatchRecyclingContext context) => SessionCurrent(context) &&
        driver.Storage.State.Ready && driver.Storage.State.Revision == context.Revision && !driver.Storage.CandidateCleanupPending;

    private static RecyclingItemFacts ItemFacts(WorkroomItemCodec.Snapshot item)
    {
        var node = item.Nodes.Count == 1 ? item.Nodes[0] : null;
        return new RecyclingItemFacts(item.Count, item.Nodes.Count, node?.SlotItems.Count ?? 0, item.Value,
            node?.Machine != null, node?.Composition != null,
            CollectionProtection.Contains(item) ||
                node != null && CollectionAcquisition.BoxReward(node.UniqueId),
            WorkroomComponentTemplates.TryWhole(item.Identifier, out _, out _, out _),
            ItemSnapshotFacts.WholeRecyclingTarget(item),
            WorkroomComponentTemplates.TryPart(item.Identifier, out _, out _, out _), node?.Part != null);
    }
    internal static bool Eligible(WorkroomItemCodec.Snapshot? item)
    {
        try { return item != null && Recycling.Eligible(ItemFacts(item)); }
        catch { return false; }
    }
    internal static bool Available(WorkroomStorageState.Record? record)
    {
        try { return record != null && Recycling.Available(SourceFacts(record)); }
        catch { return false; }
    }
    private static RecyclingSourceFacts SourceFacts(WorkroomStorageState.Record record) =>
        new(record.Id, record.Place, record.Slot, ItemFacts(record.Item));

    private sealed class Facts : IBatchRecyclingFacts
    {
        public BatchRecyclingContext Context { get; }
        public IReadOnlyList<RecyclingSourceFacts> Sources { get; }
        public string MaterialId { get; }
        public long MaterialValue { get; }
        public int RecoveryPercent { get; }
        internal readonly WorkroomStorageState.Record[] Records;
        internal readonly WorkroomItemCodec.Shape Shape;
        internal Facts(BatchRecyclingContext context, WorkroomStorageState.Record[] records, string materialId,
            WorkroomItemCodec.Snapshot quote, int percent, RecyclingSourceFacts[] sources)
        {
            Context = context; Records = records; MaterialId = materialId; MaterialValue = quote.Value;
            RecoveryPercent = percent;
            Sources = Array.AsReadOnly(sources);
            Shape = new WorkroomItemCodec.Shape { Width = quote.Footprint.Width, Height = quote.Footprint.Height,
                Cells = (byte[])quote.Footprint.Cells.Clone() };
        }
    }
    public IBatchRecyclingFacts? Capture(BatchRecyclingContext context, IReadOnlyList<string> ids, string materialId)
    {
        if (!IsCurrent(context)) return null;
        var index = IndexRecords();
        var records = new List<WorkroomStorageState.Record>(ids.Count);
        var sources = new List<RecyclingSourceFacts>(ids.Count);
        foreach (var id in ids)
        {
            if (!index.TryGetValue(id, out var record))
            {
                sources.Add(new RecyclingSourceFacts(id, "", "",
                    new RecyclingItemFacts(0, 0, 0, 0, false, false, false, false, false, false, false)));
                continue;
            }
            var copy = CloneSource(record);
            records.Add(copy);
            sources.Add(SourceFacts(copy));
        }
        var percent = RecoveryPercent;
        var selection = sources.ToArray();
        // Ordinary selection refusals do not invoke a native factory or latch a technical fault.
        var refusal = Recycling.SelectionRefusal(selection, materialId);
        if (refusal.Length != 0)
            return new Facts(context, records.ToArray(), materialId, new WorkroomItemCodec.Snapshot { Value = 1 }, percent, selection);
        var quote = CaptureMaterial(materialId);
        var facts = new Facts(context, records.ToArray(), materialId, quote, percent, selection);
        return SourcesCurrent(facts) ? facts : null;
    }
    public bool Fits(IBatchRecyclingFacts facts, RecyclingPlan plan)
    {
        var value = (Facts)facts;
        var shapes = Enumerable.Range(0, checked((int)plan.OutputCount)).Select(_ =>
            new WorkroomStorageState.Record { Item = new WorkroomItemCodec.Snapshot { Footprint = value.Shape } });
        return WorkroomStorageState.PlaceAll(Remainders(value), shapes);
    }
    public IBatchRecyclingCommand CreateCommand(IBatchRecyclingFacts facts, RecyclingPlan plan, Func<bool> active) =>
        new Command(this, (Facts)facts, plan, active);
    public bool TryRunCommand(object lease, Action action) => driver.Storage.TryRunRecyclingCommand(driver.Recycling, lease, action);

    private sealed class Command : IBatchRecyclingCommand
    {
        private readonly BatchRecyclingAdapter adapter;
        private readonly Facts facts;
        private readonly RecyclingPlan plan;
        private readonly Func<bool> active;
        private FormalStoragePublication? proof;
        private bool attempted;
        public string Refusal { get; private set; } = "changed";
        internal Command(BatchRecyclingAdapter adapter, Facts facts, RecyclingPlan plan, Func<bool> active)
        { this.adapter = adapter; this.facts = facts; this.plan = plan; this.active = active; }
        private bool Current() => active() && adapter.SourcesCurrent(facts);
        public bool Commit()
        {
            if (attempted) throw new InvalidOperationException("回收命令不能重放。");
            attempted = true;
            if (!Current()) return false;
            if (!plan.Allowed || plan.OutputCount <= 0 || plan.OutputCount > adapter.MaxOutputs)
                throw new InvalidOperationException("回收产量无效。");
            var outputs = new List<WorkroomStorageState.Record>((int)plan.OutputCount);
            for (var i = 0; i < plan.OutputCount; i++)
            {
                var output = CaptureMaterial(facts.MaterialId);
                if (output.Value != facts.MaterialValue || !WorkroomItemCodec.SameShape(output.Footprint, facts.Shape))
                    return false;
                outputs.Add(new WorkroomStorageState.Record { Item = output });
                if (!active() || !adapter.IsCurrent(facts.Context))
                    return false;
            }
            // Native factories may synchronously reenter other mods. Recheck the
            // complete selected records once that native phase has completed.
            if (!Current()) return false;
            var next = Remainders(facts);
            if (!WorkroomStorageState.PlaceAll(next, outputs)) { Refusal = "full"; return false; }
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
            if (!adapter.SessionCurrent(facts.Context)) return RepairPublicationState.Unknown;
            return state == CashRepairOutcome.Committed ? RepairPublicationState.Committed :
                state == CashRepairOutcome.NotCommitted ? RepairPublicationState.NotCommitted : RepairPublicationState.Unknown;
        }
    }
    private bool SourcesCurrent(Facts facts)
    {
        if (!IsCurrent(facts.Context) || facts.RecoveryPercent != RecoveryPercent) return false;
        var index = IndexRecords();
        foreach (var expected in facts.Records)
            if (!index.TryGetValue(expected.Id, out var actual) || !SameSource(expected, actual) ||
                !Recycling.Available(SourceFacts(actual))) return false;
        return true;
    }
    private static Dictionary<string, WorkroomStorageState.Record> IndexRecords()
    {
        var result = new Dictionary<string, WorkroomStorageState.Record>(StringComparer.Ordinal);
        foreach (var record in (WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).State.Items)
            if (!result.TryAdd(record.Id, record)) throw new InvalidOperationException("回收来源身份重复。");
        return result;
    }
    private static List<WorkroomStorageState.Record> Remainders(Facts facts)
    {
        var ids = new HashSet<string>(facts.Records.Select(record => record.Id), StringComparer.Ordinal);
        return (WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).State.Items.Where(record => !ids.Contains(record.Id)).ToList();
    }
    internal static WorkroomStorageState.Record CloneSource(WorkroomStorageState.Record record)
    {
        var copy = ItemSnapshotData.Copy(record);
        WorkroomItemCodec.Validate(copy.Item);
        return copy;
    }
    internal static bool SameSource(WorkroomStorageState.Record expected, WorkroomStorageState.Record actual) =>
        expected.Id == actual.Id && expected.Place == actual.Place && expected.Slot == actual.Slot &&
        expected.X == actual.X && expected.Y == actual.Y && expected.HasReturnTo == actual.HasReturnTo &&
        ItemSnapshotData.Same(expected.ReturnTo, actual.ReturnTo) && ItemSnapshotData.SameToken(expected.Extra, actual.Extra) &&
        ItemSnapshotData.Same(expected.Item, actual.Item);
    private static WorkroomItemCodec.Snapshot CaptureMaterial(string id)
    {
        if (!Recycling.IsMaterial(id) || (WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).CandidateCleanupPending)
            throw new InvalidOperationException("回收材料选择或临时清理不可用。");
        var snapshot = WorkroomComponentParts.CaptureFactory(() => DirectoryMaster.Item(id, true)
            ?? throw new InvalidOperationException("材料工厂缺失：" + id));
        WorkroomItemCodec.Validate(snapshot);
        if ((WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).CandidateCleanupPending || snapshot.Identifier != id || snapshot.Count != 1 || snapshot.Value <= 0 ||
            snapshot.Broken || snapshot.Nodes.Count != 1 || snapshot.Nodes[0].Part != null || snapshot.Nodes[0].Machine != null ||
            snapshot.Nodes[0].Composition != null || snapshot.Nodes[0].SlotItems.Count != 0)
            throw new InvalidOperationException("材料价格、身份或完整信息无效：" + id);
        return snapshot;
    }
    internal static string Label(string key, params object[] args) => LanguageText.Get("workroom.recycle." + key, args);
    public string Text(string key, params object[] args) => Label(key, args);
    public string MaterialName(string id) => LanguageText.Get("material." + id);
    public void Notify(string key) { driver.Storage.NotifyText(Label(key)); driver.RoomAudio.Notice(key); }
    public void Report(string phase, Exception error) => Core.Log?.Warning("混合回收 " + phase + "：" + error);
}
