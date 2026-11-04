using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

internal sealed class PartProcessingAdapter : IPartProcessingAdapter
{
    private readonly WorkroomDriver driver;
    internal PartProcessingAdapter(WorkroomDriver driver) { this.driver = driver; }
    public string Locale => LanguageText.IsChinese ? "zh" : "en";
    public bool CashPending => driver.CashRepair.Pending;
    public bool RecoverCash() => driver.CashRepair.RecoverPending() && driver.ComponentAssembly.RecoverPending() && driver.MachineAssembly.RecoverPending();
    public PartProcessingContext? ReadContext()
    {
        var state = driver.Storage.State;
        if (!driver.Enabled || !state.Ready || !driver.CollectionEffects.Current.Ready || driver.Storage.Busy || driver.Storage.CandidateCleanupPending)
            return null;
        var owner = NativeGameAccess.ExistingStore;
        if (owner == null || !driver.Storage.SessionMatches(owner)) return null;
        return new PartProcessingContext(owner, owner.runID, owner.saveSlotId, state.Epoch, state.Revision,
            driver.CollectionEffects.Current.BenefitsRevision, WorkroomComponentAssembly.At(WorkroomComponentAssembly.Disassembly)?.Id ?? "",
            owner.GetCash(), Locale);
    }
    public bool IsCurrentAfterCommit(PartProcessingContext context) =>
        ReferenceEquals(WorkroomDriver.Current, driver) && driver.Enabled &&
        ReferenceEquals(NativeGameAccess.ExistingStore, context.Owner) &&
        context.Owner is PlayerStore owner && driver.Storage.SessionMatches(owner) &&
        owner.runID == context.Run && owner.saveSlotId == context.Slot && driver.Storage.State.Epoch == context.Epoch;
    public bool IsCurrent(PartProcessingContext context) => IsCurrentAfterCommit(context) &&
        driver.Storage.State.Ready && driver.Storage.State.Revision == context.Revision &&
        driver.CollectionEffects.Current.Ready && driver.CollectionEffects.Current.BenefitsRevision == context.BenefitsRevision &&
        (WorkroomComponentAssembly.At(WorkroomComponentAssembly.Disassembly)?.Id ?? "") == context.SourceId &&
        Locale == context.Locale && !driver.Storage.CandidateCleanupPending;

    private sealed class Facts : IPartProcessingFacts
    {
        public PartProcessingContext Context { get; }
        public PartTargetFacts Target { get; }
        public IReadOnlyList<PartMaterialQuote> Quotes { get; }
        public IReadOnlyList<MaterialUnit> Materials { get; }
        public int RecoveryPercent { get; }
        public string ObjectName => Source?.Item.DisplayName ?? "";
        internal readonly WorkroomStorageState.Record? Source;
        internal readonly IReadOnlyList<WorkroomStorageState.Record> Before;
        internal Facts(PartProcessingContext context, PartTargetFacts target, PartMaterialQuote[] quotes,
            MaterialUnit[] materials, WorkroomStorageState.Record? source,
            IReadOnlyList<WorkroomStorageState.Record> before, int percent)
        { Context = context; Target = target; Quotes = quotes; Materials = materials; Source = source;
            Before = before; RecoveryPercent = percent; }
    }
    public IPartProcessingFacts Capture(PartProcessingContext context, PartProcessingMode mode)
    {
        if (!IsCurrent(context)) throw new InvalidOperationException("处理上下文已变化。");
        var state = driver.Storage.State;
        var source = WorkroomComponentAssembly.At(WorkroomComponentAssembly.Disassembly);
        var target = new PartTargetFacts();
        if (source != null)
        {
            var item = source.Item;
            WorkroomItemCodec.Validate(item);
            var part = WorkroomComponentTemplates.TryPart(item.Identifier, out var family, out var kind, out _);
            var spec = ComponentCatalog.Find(item.Identifier);
            target.Present = true; target.Count = item.Count; target.Broken = item.Broken; target.Value = item.Value;
            target.Whole = WorkroomComponentTemplates.TryWhole(item.Identifier, out _, out _, out _);
            target.ExtraWhole = ItemSnapshotFacts.WholeRecyclingTarget(item);
            target.Leaf = part && item.Count == 1 && item.Nodes.Count == 1 &&
                item.Nodes[0].Machine == null && item.Nodes[0].Composition == null && item.Nodes[0].SlotItems.Count == 0;
            target.Family = part ? family.Key : ""; target.Kind = part ? kind : "";
            target.Tier = part ? WorkroomComponentParts.ProcessingTier(item) : spec?.Tier ?? 0;
            target.CollectionTypeId = CollectionRepair.IsTarget(item) ? CollectionCatalog.Find(item.Identifier)!.TypeId : "";
            if (target.CollectionTypeId.Length != 0) target.Broken = ItemSnapshotFacts.SnapshotBroken(item);
            target.IntactValue = target.CollectionTypeId.Length != 0 ? item.Value :
                target.Leaf ? WorkroomComponentParts.IntactValue(item) : 0;
            target.Protected = mode != PartProcessingMode.Repair &&
                (CollectionProtection.Contains(item) || CollectionAcquisition.BoxReward(item.Nodes[0].UniqueId));
            target.RepairableCase = spec?.Owner.IsCase == true &&
                PCExpansion.Logic.Workroom.MachineRepair.BodyRepairAllowed(WorkroomMachineAssembly.Case, spec.Tier,
                    driver.CollectionEffects.Current.Benefits.UnlockHighTierBareCaseRepair);
        }
        var before = state.Items;
        var eligibility = PartProcessing.Eligibility(mode, target);
        var needsMaterials = eligibility.Length == 0 && mode == PartProcessingMode.Repair &&
            !CashRepair.IsCashPart(target.Family, target.Kind);
        var units = needsMaterials ? before.Where(record => WorkroomComponentParts.UsableMaterial(record, record.Item.Identifier))
            .Select(record => new MaterialUnit(record.Id, record.Item.Identifier, record.Place == "room")).ToArray() : Array.Empty<MaterialUnit>();
        var quotes = new List<PartMaterialQuote>();
        if (eligibility.Length == 0)
        {
            if (mode == PartProcessingMode.Repair && !CashRepair.IsCashPart(target.Family, target.Kind))
                foreach (var id in PartProcessing.Requirements(target).Keys) quotes.Add(QuoteMaterial(id));
            else if (mode == PartProcessingMode.Discard && target.Value != 0)
                foreach (var id in Recycling.MaterialIds) quotes.Add(QuoteMaterial(id));
        }
        if (!IsCurrent(context)) throw new InvalidOperationException("材料报价期间处理上下文已变化。");
        return new Facts(context, target, quotes.ToArray(), units, source, before, BatchRecyclingAdapter.RecoveryPercent);
    }

    private sealed class SealData : IPartProcessingSeal
    {
        public IPartProcessingFacts Facts { get; }
        internal readonly WorkroomStorageState.Record Source;
        internal SealData(Facts facts, WorkroomStorageState.Record source) { Facts = facts; Source = source; }
    }
    public IPartProcessingSeal Seal(IPartProcessingFacts facts)
    {
        var value = (Facts)facts;
        if (!IsCurrent(value.Context) || value.Source == null) throw new InvalidOperationException("报废目标已变化。");
        return new SealData(value, CloneDiscardSource(value.Source));
    }
    public bool SealCurrent(IPartProcessingSeal seal, bool exact)
    {
        var value = (SealData)seal;
        if (!IsCurrent(value.Facts.Context)) return false;
        var actual = WorkroomComponentAssembly.At(WorkroomComponentAssembly.Disassembly);
        var expected = value.Source;
        return actual != null && actual.Id == expected.Id && actual.Place == expected.Place && actual.Slot == expected.Slot &&
            actual.X == expected.X && actual.Y == expected.Y && actual.Item.Count == 1 &&
            (!exact || SameSnapshot(expected.Item, actual.Item));
    }
    public IPartProcessingCommand CreateCommand(IPartProcessingFacts facts, PartProcessingPlan plan,
        Func<bool> active, IPartProcessingSeal? seal) => new Command(this, (Facts)facts, plan, active, seal);
    public bool TryRunCommand(object lease, Action action) => driver.Storage.TryRunPartCommand(driver.PartProcessing, lease, action);

    private sealed class Command : IPartProcessingCommand
    {
        private readonly PartProcessingAdapter adapter;
        private readonly Facts facts;
        private readonly PartProcessingPlan plan;
        private readonly Func<bool> active;
        private readonly IPartProcessingSeal? seal;
        private FormalStoragePublication? proof;
        private ICashRepairCommand? cashCommand;
        private bool attempted;
        internal Command(PartProcessingAdapter adapter, Facts facts, PartProcessingPlan plan,
            Func<bool> active, IPartProcessingSeal? seal)
        { this.adapter = adapter; this.facts = facts; this.plan = plan; this.active = active; this.seal = seal; }
        private bool Current() => active() && adapter.IsCurrent(facts.Context);
        public bool Commit()
        {
            if (attempted) throw new InvalidOperationException("处理命令不能再次提交。");
            attempted = true;
            if (!Current()) return false;
            var source = facts.Source ?? throw new InvalidOperationException("处理目标缺失。");
            if (seal != null && !adapter.SealCurrent(seal, true)) return false;
            var consumed = new HashSet<string>(plan.ConsumedRecordIds, StringComparer.Ordinal);
            var next = facts.Before.Where(record => !consumed.Contains(record.Id)).ToList();
            if (seal != null)
            {
                if (facts.RecoveryPercent != BatchRecyclingAdapter.RecoveryPercent ||
                    facts.Target.Value != source.Item.Value || next.RemoveAll(record => record.Id == source.Id) != 1)
                    throw new InvalidOperationException("报废目标或回收预算已变化。");
            }
            else
            {
                var collectionRepair = facts.Target.CollectionTypeId.Length != 0;
                var repaired = collectionRepair ? CollectionRepair.RepairSnapshot(source.Item) : RepairSnapshot(source.Item);
                if (!collectionRepair) ValidateRepair(source.Item, repaired);
                if (!Current()) return false;
                next[next.FindIndex(record => record.Id == source.Id)] = WorkroomStorageState.Copy(source, item: repaired);
                if (plan.CashRepair)
                {
                    cashCommand = CashRepairAdapter.Prepare((PlayerStore)facts.Context.Owner, facts.Context.Cash,
                        facts.Context.Epoch, facts.Context.Revision, next,
                        () => { if (!Current()) throw new InvalidOperationException("现金处理目标已变化。"); });
                    var outcome = adapter.driver.CashRepair.Execute(cashCommand, checked((int)plan.Fee), facts.Context.Cash);
                    if (outcome != CashRepairOutcome.Committed)
                        throw new InvalidOperationException("现金处理尚未提交或仍待恢复。", adapter.driver.CashRepair.LastError);
                    return true;
                }
                CollectionMaterialReturnAdapter.ReturnMaterial(next, facts.Before, source.Item,
                    plan.Materials.ToDictionary(value => value.Id, value => value.Required, StringComparer.Ordinal));
            }
            if (!Current() || seal != null && !adapter.SealCurrent(seal, true)) return false;
            if (seal == null)
            {
                var ledger = adapter.driver.Storage.State.Collection;
                if (facts.Target.CollectionTypeId.Length != 0)
                {
                    var entry = ledger.Entries.Single(value => value.TypeId == facts.Target.CollectionTypeId &&
                        value.RecordId == source.Id && value.NativeId == source.Item.Nodes[0].UniqueId);
                    ledger = CollectionLedger.MarkRepaired(ledger, entry.TypeId, entry.InstanceId);
                }
                CollectionAcquisition.RecordRepair(ledger, source.Item);
                proof = adapter.driver.Storage.PrepareExternalCollectionReplacement(next, ledger, facts.Context.Epoch, facts.Context.Revision);
            }
            else proof = adapter.driver.Storage.PrepareExternalReplacement(next, facts.Context.Epoch, facts.Context.Revision);
            if (!Current() || seal != null && !adapter.SealCurrent(seal, true)) return false;
            adapter.driver.Storage.ApplyExternalPublication(proof);
            BusinessRuntime.Wake();
            return true;
        }
        public RepairPublicationState Inspect()
        {
            if (cashCommand == null && proof == null) return RepairPublicationState.NotCommitted;
            if (!adapter.IsCurrentAfterCommit(facts.Context)) return RepairPublicationState.Unknown;
            CashRepairOutcome state;
            if (cashCommand != null)
            {
                if (adapter.driver.CashRepair.Pending) return RepairPublicationState.Unknown;
                state = cashCommand.Inspect();
            }
            else state = adapter.driver.Storage.InspectForwardPublication(proof!);
            if (!adapter.IsCurrentAfterCommit(facts.Context)) return RepairPublicationState.Unknown;
            return state == CashRepairOutcome.Committed ? RepairPublicationState.Committed :
                state == CashRepairOutcome.NotCommitted ? RepairPublicationState.NotCommitted : RepairPublicationState.Unknown;
        }
    }
    private static WorkroomItemCodec.Snapshot RepairSnapshot(WorkroomItemCodec.Snapshot source) => WorkroomComponentParts.Repair(source);
    private static void ValidateRepair(WorkroomItemCodec.Snapshot source, WorkroomItemCodec.Snapshot repaired)
    {
        if (repaired.Broken || repaired.Count != source.Count ||
            repaired.Identifier != WorkroomComponentTemplates.Definition(source.Identifier).Identifier ||
            repaired.Value != WorkroomComponentParts.IntactValue(source) ||
            repaired.Nodes[0].Part?.CapacityGB != source.Nodes[0].Part?.CapacityGB ||
            repaired.Nodes[0].Part?.Specification != source.Nodes[0].Part?.Specification ||
            !WorkroomItemCodec.Identities(repaired).SequenceEqual(WorkroomItemCodec.Identities(source)))
            throw new InvalidOperationException("修后状态、价值或身份不符合原件记录。");
    }
    private static PartMaterialQuote QuoteMaterial(string id)
    {
        if ((WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).CandidateCleanupPending) throw new InvalidOperationException("临时物品回收尚未完成。");
        var snapshot = WorkroomComponentParts.CaptureFactory(() => DirectoryMaster.Item(id, true)
            ?? throw new InvalidOperationException("材料工厂缺失：" + id));
        if ((WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).CandidateCleanupPending || snapshot.Identifier != id || snapshot.Count != 1 || snapshot.Value <= 0 ||
            snapshot.Broken || snapshot.Nodes.Count != 1 || snapshot.Nodes[0].Composition != null || snapshot.Nodes[0].SlotItems.Count != 0)
            throw new InvalidOperationException("材料价格或完整信息不可用：" + id);
        return new PartMaterialQuote(id, snapshot.Value);
    }
    public string Text(string key, params object[] args) => WorkroomComponentTemplates.Text(key, args);
    public string Label(string key, params object[] args) => WorkroomPanelSkin.Text(key, args);
    public string MaterialName(string id) => LanguageText.Get("material." + id);
    public void Notify(string key) => WorkroomComponentAssembly.Notice(driver.RoomAudio, key);
    public void ReturnSource(long epoch)
    { if (driver.Placement.AutoReturn) driver.Placement.ReturnSlots(new[] { WorkroomComponentAssembly.Disassembly }, epoch); }
    public void Report(string phase, Exception error) => Core.Log?.Error("工作间子件处理 " + phase + ": " + error);
    internal static WorkroomStorageState.Record CloneDiscardSource(WorkroomStorageState.Record record)
    {
        if (record.Item.Count != 1) throw new InvalidOperationException("报废只支持独立单件。");
        var snapshot = ItemSnapshotData.Copy(record.Item);
        WorkroomItemCodec.Validate(snapshot);
        return WorkroomStorageState.Copy(record, item: snapshot);
    }

    private static bool SameSnapshot(WorkroomItemCodec.Snapshot a, WorkroomItemCodec.Snapshot b)
    {
        a = WorkroomItemCodec.ComparisonSnapshot(a);
        b = WorkroomItemCodec.ComparisonSnapshot(b);
        return a.Version == b.Version && a.Name == b.Name && a.Value == b.Value && a.Sprite == b.Sprite && a.Atlas == b.Atlas &&
        a.Broken == b.Broken && a.Orientation == b.Orientation && a.Flipped == b.Flipped &&
        WorkroomItemCodec.SameShape(a.Footprint, b.Footprint) && WorkroomItemCodec.Equivalent(a, b) &&
        a.Nodes.Zip(b.Nodes, (left, right) => ExactJson(
            WorkroomJson.Token(left, WorkroomStorageState.JsonOptions),
            WorkroomJson.Token(right, WorkroomStorageState.JsonOptions))).All(equal => equal);
    }

    // Destructive processing requires all preview facts. Object ordering is
    // harmless; no node field is omitted.
    private static bool ExactJson(JToken a, JToken b)
    {
        if (a.Type != b.Type) return false;
        if (a.Type == JTokenType.Object)
        {
            var fields = a.Properties().ToArray();
            if (fields.Length != b.Properties().Count()) return false;
            foreach (var field in fields)
                if (!b.TryField(field.Name, out var other) || !ExactJson(field.Value, other)) return false;
            return true;
        }
        if (a.Type == JTokenType.Array)
        {
            if (a.Count() != b.Count()) return false;
            for (var i = 0; i < a.Count(); i++) if (!ExactJson(a[i], b[i])) return false;
            return true;
        }
        return a.Type == JTokenType.String ? a.TextValue() == b.TextValue() : a.ToString(Formatting.None) == b.ToString(Formatting.None);
    }

}
