using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PCExpansion.Logic.Workroom;
using UnityEngine;

namespace PCExpansion;

// Owns the native session and the conversion between its one custody document and pure repair facts.
internal sealed class MachineRepairAdapter : IMachineRepairAdapter
{
    private readonly WorkroomDriver? driver = WorkroomDriver.Current;
    private sealed class Facts : IRepairFacts
    {
        public RepairContext Context { get; }
        internal readonly WorkroomStorageState.Record? Source;
        internal readonly IReadOnlyList<WorkroomStorageState.Record> Before;
        public BodyFacts Body { get; }
        public bool HighTierCaseUnlocked { get; }
        public IReadOnlyList<MaterialUnit> Materials { get; }
        public string ObjectName => Source?.Item.DisplayName ?? "";
        internal Facts(RepairContext context, WorkroomStorageState.Record? source, IReadOnlyList<WorkroomStorageState.Record> before,
            BodyFacts body, bool unlocked, IReadOnlyList<MaterialUnit> materials)
        { Context = context; Source = source; Before = before;
            Body = body; HighTierCaseUnlocked = unlocked; Materials = materials; }
    }

    private sealed class Command : IMachineRepairCommand
    {
        private readonly MachineRepairAdapter adapter;
        private readonly Facts facts;
        private readonly RepairPlan plan;
        private readonly Func<bool> active;
        private FormalStoragePublication? proof;
        internal Command(MachineRepairAdapter adapter, Facts facts, RepairPlan plan, Func<bool> active)
        { this.adapter = adapter; this.facts = facts; this.plan = plan; this.active = active; }
        public bool Commit() => adapter.Commit(facts, plan, active, ref proof);
        public RepairPublicationState Inspect() => adapter.Inspect(proof);
    }

    private readonly PlayerStore owner;
    private readonly FormalR02.FormalStorage writer;
    private readonly string? run;
    private readonly int slot;
    private readonly long epoch;
    internal MachineRepairAdapter()
    {
        owner = NativeGameAccess.ExistingStore ?? throw new InvalidOperationException("维修运行环境没有正式会话。");
        writer = (driver ?? throw new InvalidOperationException("维修Driver已退役。")).Storage.Writer;
        run = owner.runID; slot = owner.saveSlotId; epoch = (driver ?? throw new InvalidOperationException("维修Driver已退役。")).Storage.State.Epoch;
    }

    private bool OwnerCurrent => ReferenceEquals(NativeGameAccess.ExistingStore, owner) && owner.runID == run &&
        owner.saveSlotId == slot && ReferenceEquals((driver ?? throw new InvalidOperationException("维修Driver已退役。")).Storage.Writer, writer) &&
        (driver ?? throw new InvalidOperationException("维修Driver已退役。")).Storage.SessionMatches(owner) && (driver ?? throw new InvalidOperationException("维修Driver已退役。")).Storage.State.Epoch == epoch;
    public bool SessionCurrent => OwnerCurrent && (driver ?? throw new InvalidOperationException("维修Driver已退役。")).Storage.State.Ready;
    public string Locale => LanguageText.LocaleCode;

    public RepairContext? ReadContext(string family)
    {
        if ((family != "motherboard" && family != "case") || driver?.Enabled != true || !SessionCurrent || driver?.CollectionEffects.Current.Ready != true ||
            (driver ?? throw new InvalidOperationException("维修Driver已退役。")).Storage.Busy || (driver ?? throw new InvalidOperationException("维修Driver已退役。")).Storage.CandidateCleanupPending) return null;
        return new RepairContext(owner, run, slot, epoch, (driver ?? throw new InvalidOperationException("维修Driver已退役。")).Storage.State.Revision,
            driver!.CollectionEffects.Current.BenefitsRevision, family,
            (driver ?? throw new InvalidOperationException("维修Driver已退役。")).Storage.State.FindSlot(WorkroomMachineAssembly.MainSlot(family))?.Id ?? "");
    }

    private bool IsCurrent(RepairContext stamp) => driver?.Enabled == true && SessionCurrent && ReferenceEquals(stamp.Session, owner) && stamp.Run == run &&
        stamp.SaveSlot == slot && stamp.Epoch == epoch && stamp.Revision == (driver ?? throw new InvalidOperationException("维修Driver已退役。")).Storage.State.Revision &&
        driver?.CollectionEffects.Current.Ready == true && stamp.BenefitsRevision == driver!.CollectionEffects.Current.BenefitsRevision &&
        ((driver ?? throw new InvalidOperationException("维修Driver已退役。")).Storage.State.FindSlot(WorkroomMachineAssembly.MainSlot(stamp.Family))?.Id ?? "") == stamp.SourceId &&
        !(driver ?? throw new InvalidOperationException("维修Driver已退役。")).Storage.CandidateCleanupPending;

    public IRepairFacts Capture(RepairContext stamp)
    {
        var state = (driver ?? throw new InvalidOperationException("维修Driver已退役。")).Storage.State;
        var source = state.FindSlot(WorkroomMachineAssembly.MainSlot(stamp.Family));
        var snapshot = source?.Item;
        var spec = snapshot == null ? null : ComponentCatalog.Find(snapshot.Identifier);
        var tag = stamp.Family == "motherboard" ? ComponentCatalog.MotherboardTag : ComponentCatalog.CaseTag;
        var matches = spec != null && spec.Owner.Tag == tag;
        var intactId = matches ? new ComponentCatalog.Item(spec!.Owner, spec.Tier, false).Id : "";
        var body = new BodyFacts(snapshot != null, matches, snapshot?.Count ?? 0, snapshot != null && Bare(snapshot),
            snapshot != null && Locked(snapshot), spec?.Broken == true && snapshot?.Broken == true,
            spec?.Tier ?? 0, intactId, intactId.Length == 0 ? 0 : ComponentCatalog.Find(intactId)!.Value);
        // Persistent capture/restore owns structural validation. Preview reads this trusted projection without creating native items.
        var before = state.Items;
        var materials = before.Where(record => WorkroomComponentParts.UsableMaterial(record, record.Item.Identifier))
            .Select(record => new MaterialUnit(record.Id, record.Item.Identifier, record.Place == "room")).ToArray();
        return new Facts(stamp, source, before, body,
            driver!.CollectionEffects.Current.Benefits.UnlockHighTierBareCaseRepair, materials);
    }

    public IMachineRepairCommand CreateCommand(IRepairFacts facts, RepairPlan plan, Func<bool> active) =>
        new Command(this, (Facts)facts, plan, active);
    public bool TryRunCommand(Action action) => (driver ?? throw new InvalidOperationException("维修Driver已退役。")).Storage.TryRunCommand(action);
    public string Text(string key, params object[] args) => WorkroomMachineAssembly.Text(key, args);
    public string Label(string key, params object[] args) => WorkroomPanelSkin.Text(key, args);
    public string MaterialName(string id) => LanguageText.Get("material." + id);
    public void Notify(string key) { (driver ?? throw new InvalidOperationException("维修Driver已退役。")).Storage.NotifyText(Text(key)); driver?.RoomAudio.Notice(key); }
    public void ReturnSource(string family, long operationEpoch)
    {
        if (driver?.Placement.AutoReturn == true)
            driver.Placement.ReturnSlots(new[] { WorkroomMachineAssembly.MainSlot(family) }, operationEpoch);
    }
    public void Report(string phase, RepairContext? context, Exception error) =>
        Core.Log?.Error($"工作间材料维修 {phase}; epoch={context?.Epoch ?? epoch}; revision={context?.Revision}; family={context?.Family}: {error}");

    // Called once under the storage operation lease. All changed records are private until the final publication.
    private bool Commit(Facts facts, RepairPlan plan, Func<bool> active, ref FormalStoragePublication? proof)
    {
        if (!active() || !IsCurrent(facts.Context)) return false;
        var source = facts.Source!;
        var consumed = new HashSet<string>(plan.ConsumedRecordIds, StringComparer.Ordinal);
        var next = facts.Before.Where(record => !consumed.Contains(record.Id)).ToList();
        var repaired = RepairBody(source.Item, plan);
        // Restore/Destroy invoke game callbacks; only this phase needs another context check.
        if (!active() || !IsCurrent(facts.Context)) return false;
        next[next.FindIndex(record => record.Id == source.Id)] = WorkroomStorageState.Copy(source, item: repaired);
        CollectionMaterialReturnAdapter.ReturnMaterial(next, facts.Before, source.Item,
            plan.Materials.ToDictionary(material => material.Id, material => material.Required, StringComparer.Ordinal));
        var ledger = (driver ?? throw new InvalidOperationException("维修Driver已退役。")).Storage.State.Collection;
        CollectionAcquisition.RecordRepair(ledger, source.Item, ComponentCatalog.Find(source.Item.Identifier) is { Owner.IsCase: true, Tier: 3 });
        // The repaired body, returned material and optional achievement share one
        // after-image. Borrowed goods deliberately contribute no achievement.
        proof = (driver ?? throw new InvalidOperationException("维修Driver已退役。")).Storage.PrepareExternalCollectionReplacement(next, ledger, facts.Context.Epoch, facts.Context.Revision);
        (driver ?? throw new InvalidOperationException("维修Driver已退役。")).Storage.ApplyExternalPublication(proof);
        BusinessRuntime.Wake();
        return true;
    }

    private RepairPublicationState Inspect(FormalStoragePublication? proof)
    {
        if (proof == null) return RepairPublicationState.NotCommitted;
        // Observe the original writer directly, without requiring the old
        // revision or a successful projection refresh after the publication.
        if (!OwnerCurrent) return RepairPublicationState.Unknown;
        var observed = (driver ?? throw new InvalidOperationException("维修Driver已退役。")).Storage.InspectForwardPublication(proof);
        return observed == CashRepairOutcome.Committed ? RepairPublicationState.Committed :
            observed == CashRepairOutcome.NotCommitted ? RepairPublicationState.NotCommitted : RepairPublicationState.Unknown;
    }

    private static bool Bare(WorkroomItemCodec.Snapshot snapshot) => snapshot.Nodes.Count == 1 &&
        snapshot.Nodes[0].Machine == null && snapshot.Nodes[0].Composition == null && snapshot.Nodes[0].SlotItems.Count == 0;
    private static bool Locked(WorkroomItemCodec.Snapshot snapshot)
    {
        var node = snapshot.Nodes[0];
        return Active(node.State) || Active(node.ModifiedState);
        static bool Active(Dictionary<string, Dictionary<string, JToken>> state) =>
            state.TryGetValue(CaseUnboxing.LockedTagName, out var fields) && fields.TryGetValue("valueEnabled", out var value) &&
            value.Type == JTokenType.Boolean && value.BoolValue();
    }

    internal static WorkroomItemCodec.Snapshot RepairBody(WorkroomItemCodec.Snapshot source, RepairPlan plan)
    {
        var native = JsonUtility.FromJson<SaveState>(source.Payload);
        var saved = native.saveItems[0];
        var candidate = WorkroomItemCodec.Restore(source);
        WorkroomItemCodec.Snapshot result;
        try
        {
            var item = candidate.Root;
            if (item.IsTag(CaseUnboxing.LockedTagName) || CaseContents.HasAnyStoredContents(item))
                throw new InvalidOperationException("上锁或有内容的本体必须先拆出内部物品。");
            ComponentItemDefinitions.ApplyWhole(item, plan.IntactId);
            // ApplySpec owns specification fields only. Preserve native shape and unknown instance state.
            item.SetShape(saved.itemShape.Build());
            item.modifiedShape = saved.itemModifiedShape.Build();
            item.RemoveAllGameItemType();
            foreach (var type in saved.itemTypes)
                if (type != "CONTRABAND" && type != "PCREPAIR_HIGH_END_PARTS") item.SetGameItemType(type);
            var merged = WorkroomItemCodec.Capture(item);
            var original = ItemSnapshotData.Copy(source).Nodes[0];
            var changed = merged.Nodes[0];
            foreach (var scalar in original.Scalars)
                if (!RepairScalar(scalar.Key)) changed.Scalars[scalar.Key] = scalar.Value;
            PreserveTags(original.State, changed.State);
            PreserveTags(original.ModifiedState, changed.ModifiedState);
            changed.Features = original.Features.Where(feature => !TradeFeature(feature))
                .Concat(changed.Features.Where(TradeFeature)).ToList();
            changed.Effects = original.Effects; changed.EffectsNull = original.EffectsNull;
            ItemSnapshotFacts.Invalidate(merged);
            WorkroomItemCodec.RestoreLeafOnto(merged, item);
            item.SetValue(plan.IntactValue);
            result = WorkroomItemCodec.Capture(item);
            VerifyPreserved(source.Nodes[0], result.Nodes[0]);
            if (result.Identifier != plan.IntactId || result.Broken || result.Value != plan.IntactValue ||
                result.Count != source.Count || !Bare(result) || result.Orientation != source.Orientation || result.Flipped != source.Flipped ||
                !WorkroomItemCodec.SameShape(result.Footprint, source.Footprint) ||
                !WorkroomItemCodec.Identities(result).SequenceEqual(WorkroomItemCodec.Identities(source)) ||
                result.Nodes[0].State.Keys.Concat(result.Nodes[0].ModifiedState.Keys).Any(RepairTag))
                throw new InvalidOperationException("修后本体、形状、身份或价值不符合原记录。");
        }
        finally { WorkroomItemCodec.Destroy(candidate); }
        if ((WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).CandidateCleanupPending) throw new InvalidOperationException("本体维修候选尚未清理。");
        // A fresh native restore verifies factory/onLoaded behavior for the completed snapshot before custody changes.
        var verification = WorkroomItemCodec.Restore(result);
        WorkroomItemCodec.Destroy(verification);
        if ((WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).CandidateCleanupPending) throw new InvalidOperationException("本体维修回读候选尚未清理。");
        return result;
    }

    private static string Plain(string name) => name.StartsWith("_", StringComparison.Ordinal) && name.EndsWith("_k__BackingField", StringComparison.Ordinal)
        ? name.Substring(1, name.Length - 17) : name;
    private static bool RepairScalar(string name) => Plain(name) is "identifier" or "identifierName" or "name" or
        "shortDescription" or "longDescription" or "flavorText" or "spritePath" or "spriteAtlasPath" or
        "unitValue" or "unitBaseValue" or "lateUnitValue" or "backupUnitValue" or "soundContainerOpen" or "soundContainerClose" or "ITEM_TYPE_STRING";
    private static bool RepairTag(string tag) => tag == ComponentCatalog.BrokenTag || tag == "BROKEN_MACHINE";
    private static bool TradeTag(string tag) => tag == AssemblerClients.PurchaseTag || tag == UpperBuyerClients.PurchaseTag ||
        tag == "IGNORE_CHILD_VALUE" || tag == "CONTRABAND_ITEM_TAG" || tag == "CONTRABAND_LEVEL" ||
        tag is "CONTRABAND_LEVEL_NONE" or "CONTRABAND_LEVEL_LOW" or "CONTRABAND_LEVEL_MID" or "CONTRABAND_LEVEL_HIGH" or "CONTRABAND_LEVEL_CRITICAL";
    private static void PreserveTags(Dictionary<string, Dictionary<string, JToken>> original,
        Dictionary<string, Dictionary<string, JToken>> changed)
    {
        foreach (var pair in original) if (!RepairTag(pair.Key) && !TradeTag(pair.Key)) changed[pair.Key] = pair.Value;
        foreach (var tag in changed.Keys.Where(RepairTag).ToArray()) changed.Remove(tag);
    }
    private static bool TradeFeature(WorkroomItemCodec.Feature feature) => feature.Scalars.Any(pair =>
        (Plain(pair.Key) is "identifier" or "category") && pair.Value.Type == JTokenType.String &&
        (pair.Value.TextValue() is "pcrepair.high_end_markup" or "retailMarkUp" or "contrabandMarkUp" or
            "discountedHighContraband" or CaseEconomy.MachinePriceFeatureId));
    private static void VerifyPreserved(WorkroomItemCodec.Node source, WorkroomItemCodec.Node repaired)
    {
        foreach (var scalar in source.Scalars)
            if (!RepairScalar(scalar.Key) && (!repaired.Scalars.TryGetValue(scalar.Key, out var value) ||
                scalar.Value.ToString(Formatting.None) != value.ToString(Formatting.None)))
                throw new InvalidOperationException("维修改变了本体实例字段：" + scalar.Key);
        VerifyTags(source.State, repaired.State); VerifyTags(source.ModifiedState, repaired.ModifiedState);
        var before = source.Features.Where(feature => !TradeFeature(feature)).ToList();
        var after = repaired.Features.Where(feature => !TradeFeature(feature)).ToList();
        if (WorkroomJson.Serialize(before, WorkroomStorageState.JsonOptions) != WorkroomJson.Serialize(after, WorkroomStorageState.JsonOptions) ||
            source.EffectsNull != repaired.EffectsNull ||
            WorkroomJson.Serialize(source.Effects, WorkroomStorageState.JsonOptions) != WorkroomJson.Serialize(repaired.Effects, WorkroomStorageState.JsonOptions))
            throw new InvalidOperationException("维修改变了本体额外特性、条件或效果。");
    }
    private static void VerifyTags(Dictionary<string, Dictionary<string, JToken>> source,
        Dictionary<string, Dictionary<string, JToken>> repaired)
    {
        foreach (var tag in source)
        {
            if (RepairTag(tag.Key) || TradeTag(tag.Key)) continue;
            if (!repaired.TryGetValue(tag.Key, out var other) || tag.Value.Count != other.Count ||
                tag.Value.Any(field => !other.TryGetValue(field.Key, out var value) || field.Value.ToString(Formatting.None) != value.ToString(Formatting.None)))
                throw new InvalidOperationException("维修改变了本体永久标记：" + tag.Key);
        }
    }
}
