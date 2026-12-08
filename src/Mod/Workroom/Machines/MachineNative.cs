using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

// Saved machine validation and native behaviour refresh, including dedicated machines.
internal static partial class WorkroomMachineAssembly
{
    internal enum DetectionStatus { Invalid, BodyBroken, InternalBroken, MissingParts, RamMismatch, TierSpan, Complete }
    internal sealed class Assessment
    {
        internal Assessment(DetectionStatus status, List<CaseEconomy.PartRecord>? parts = null, string[]? missing = null)
        {
            Status = status; Parts = parts ?? new(); Missing = missing ?? Array.Empty<string>();
            pure = new MachineAssessmentResult((MachineDetectionStatus)status,
                Parts.Select(part => new MachinePartFacts(KindForTag(part.TypeTag), part.Tier, part.Broken)), Missing);
        }
        internal DetectionStatus Status { get; }
        internal IReadOnlyList<CaseEconomy.PartRecord> Parts { get; }
        internal IReadOnlyList<string> Missing { get; }
        private readonly MachineAssessmentResult pure;
        internal bool Complete => pure.Complete;
        internal bool AllowsTierRange(int minimum, int maximum) => pure.AllowsTierRange(minimum, maximum);
        internal bool UpperShowcaseEligible => pure.UpperShowcaseEligible;
        internal bool Intact => pure.Intact;
        internal bool HighEnd => pure.HighEnd;
        internal bool HighContraband => pure.HighContraband;
    }
    internal static string KindForTag(string tag) =>
        tag == ComponentCatalog.HddTag ? "storage" : tag == ComponentCatalog.MotherboardTag ? "motherboard" :
        tag == ComponentCatalog.CpuTag ? "cpu" : tag == ComponentCatalog.CoolerTag ? "cooler" :
        tag == ComponentCatalog.GpuTag ? "gpu" : tag == ComponentCatalog.RamTag ? "ram" :
        tag == ComponentCatalog.PsuTag ? "psu" : tag == ComponentCatalog.FanTag ? "fan" : tag;
    internal static MachineInfo? Read(GameItem item)
    {
        if (!item.IsTag(Tag)) return null;
        var info = ItemSnapshotCodec.Decode<MachineInfo>(item.state.GetTag(Tag).valueString)
            ?? throw new InvalidOperationException("机器组成记录为空。");
        ValidateInfo(info, Core.Clean(item.identifier), item.uniqueId); return info;
    }
    internal static void ValidateInfo(MachineInfo info, string identifier, int identity) => ValidateInfoCore(info, identifier, identity, false);
    private static void ValidateInfoCore(MachineInfo info, string identifier, int identity, bool allowEmpty)
    {
        if (info == null) throw new InvalidOperationException("机器本体记录无效。");
#if FORMAL_R04
        if (ServerRoomMachine.IsKind(info.Kind))
        { ServerRoomMachine.ValidateInfo(info, identifier, identity); return; }
#endif
        if (info.Version != 3 || (info.Kind != Motherboard && info.Kind != Case) || info.Parts == null || !allowEmpty && info.Parts.Count == 0 ||
            !IsBody(info.Kind, info.Body) || !Bare(info.Body) || info.Body.Identifier != identifier || info.Body.Nodes[0].UniqueId != identity)
            throw new InvalidOperationException("机器本体记录无效。");
        WorkroomItemCodec.Validate(info.Body);
        var tier = ComponentCatalog.Find(identifier)!.Tier; var slots = new HashSet<string>(); var identities = new HashSet<int> { identity };
        foreach (var part in info.Parts)
        {
            if (part == null || part.Index < 0 || part.Index >= Count(info.Kind, part.Kind, tier) || !Matches(part.Kind, part.Item) || WrongPlatform(info.Body, part.Item) ||
                !slots.Add(part.Kind + "." + part.Index)) throw new InvalidOperationException("机器内部安装槽无效。");
            WorkroomItemCodec.Validate(part.Item);
            foreach (var id in WorkroomItemCodec.Identities(part.Item)) if (!identities.Add(id)) throw new InvalidOperationException("机器内部身份重复。");
        }
    }
    internal static void ValidateNode(WorkroomItemCodec.Node node)
    {
        if (node.Machine == null) return;
#if FORMAL_R04
        if (ServerRoomMachine.IsKind(node.Machine.Kind))
        { ServerRoomMachine.ValidateNode(node); return; }
#endif
        ValidateInfo(node.Machine, node.Identifier, node.UniqueId);
        if (node.Composition != null || node.SlotItems.Count != 0 || !ActiveTag(node, Tag))
            throw new InvalidOperationException("机器组成快照与标签不一致。");
        // NativeItemCodec.Validate checks detached references at the complete snapshot boundary.
    }
    internal static int ConfigurationTier(MachineInfo info) => MachineAssessment.ConfigurationTier(Flatten(info)
        .Select(part => new MachinePartFacts(KindForTag(part.TypeTag), part.Tier, part.Broken)));
    internal static List<CaseEconomy.PartRecord> Flatten(MachineInfo info) => FlattenCore(info, false);
    internal static List<CaseEconomy.PartRecord> FlattenSale(MachineInfo info) => FlattenCore(info, true);
    private static List<CaseEconomy.PartRecord> FlattenCore(MachineInfo info, bool sale)
    {
#if FORMAL_R04
        if (ServerRoomMachine.IsKind(info.Kind)) return sale ? ServerRoomMachine.FlattenSale(info) : ServerRoomMachine.Flatten(info);
#endif
        var result = new List<CaseEconomy.PartRecord>();
        if (info.Kind == Motherboard) Add(info.Body, result, false, sale);
        foreach (var part in info.Parts) Add(part.Item, result, true, sale);
        return result;
    }
    private static void Add(WorkroomItemCodec.Snapshot item, List<CaseEconomy.PartRecord> result, bool nested, bool sale)
    {
        if (nested && item.Nodes[0].Machine is { } machine) { result.AddRange(FlattenCore(machine, sale)); return; }
        if (CollectionHardwareProfiles.TryComponent(item.Identifier, out var profile))
        {
            result.Add(new CaseEconomy.PartRecord(profile.Kind == "gpu" ? ComponentCatalog.GpuTag : ComponentCatalog.CpuTag,
                profile.Tier, SnapshotBroken(item), sale ? SaleValue(item) : item.Value)); return;
        }
        var spec = ComponentCatalog.Find(item.Identifier) ?? throw new InvalidOperationException("内部物品类别无效。");
        result.Add(new CaseEconomy.PartRecord(spec.Owner.Tag, item.Nodes[0].Composition is { } parts ? WorkroomComponentParts.EffectiveTier(parts) : spec.Tier,
            SnapshotBroken(item), sale ? SaleValue(item) : item.Value));
    }
    internal static long Value(MachineInfo info) =>
        ServerRoomMachine.IsKind(info.Kind) ? ServerRoomMachine.Value(info)
        : MachineAssembly.Value(info.Body.Value, info.Parts.Select(part => part.Item.Value));
    internal static long SaleValue(MachineInfo info) =>
        ServerRoomMachine.IsKind(info.Kind) ? ServerRoomMachine.SaleValue(info) :
        MachineAssembly.Value(info.Body.Value, info.Parts.Select(part => SaleValue(part.Item)));
    internal static long SaleValue(WorkroomItemCodec.Snapshot item) =>
        item.Nodes[0].Machine is { } machine ? SaleValue(machine) :
        item.Nodes[0].Composition is { } parts && parts[0].Nodes[0].Part?.Family == "gpu"
            ? ComponentAssembly.GraphicsQuote(ComponentFacts.Parts(parts)) : item.Value;
    private static bool SnapshotBroken(WorkroomItemCodec.Snapshot item) => ItemSnapshotFacts.SnapshotBroken(item) || ComponentCatalog.Find(item.Identifier)?.Broken == true ||
        item.Nodes[0].Composition?.Any(SnapshotBroken) == true || item.Nodes[0].Machine is { } machine && Broken(machine);
    internal static bool Broken(MachineInfo info) =>
        ServerRoomMachine.IsKind(info.Kind) ? ServerRoomMachine.Broken(info)
        : SnapshotBroken(info.Body) || info.Parts.Any(part => SnapshotBroken(part.Item));
    /// <summary>仅检查保存的实际组成；不创建实体，不刷新标签，也不依赖检测文案。</summary>
    internal static Assessment Assess(MachineInfo info) => AssessCore(info, false);
    internal static Assessment AssessDraft(MachineInfo info) => AssessCore(info, true);
    internal static MachineInfo? ReadAssessed(GameItem item, out Assessment? assessment)
    {
        var info = Read(item); // Full validation occurs here, for this call only.
        assessment = info == null ? null : AssessValidated(info);
        return info;
    }
    private static Assessment AssessCore(MachineInfo info, bool allowEmpty)
    {
        ValidateInfoCore(info, info.Body.Identifier, info.Body.Nodes[0].UniqueId, allowEmpty);
        return AssessValidated(info);
    }
    private static Assessment AssessValidated(MachineInfo info)
    {
        var parts = Flatten(info);
        var assessment = MachineAssessment.Assess(info.Kind, SnapshotBroken(info.Body),
            parts.Select(part => new MachinePartFacts(KindForTag(part.TypeTag), part.Tier, part.Broken)));
        return new((DetectionStatus)assessment.Status, parts, assessment.Missing.ToArray());
    }
    internal static bool AllowsBoardPurchase(MachineInfo? info, int bareTier, bool broken, int minimum, int maximum) =>
        !broken && (info == null ? bareTier is >= 1 and <= 5 && bareTier >= minimum && bareTier <= maximum :
            info.Kind == Motherboard && Assess(info).AllowsTierRange(minimum, maximum));
    internal static string Detection(MachineInfo info) => DetectionText(Assess(info));
    internal static string DetectionText(Assessment assessment) => assessment.Status switch
    {
        DetectionStatus.BodyBroken => Text("body_broken"),
        DetectionStatus.InternalBroken => Text("internal_broken"),
        DetectionStatus.MissingParts => Text("missing", string.Join("、", assessment.Missing.Select(kind => Text(kind)))),
        DetectionStatus.RamMismatch => Text("ram_warning"),
        DetectionStatus.TierSpan => Text("tier_warning"),
        DetectionStatus.Complete => Text("complete"),
        _ => Text("wrong_slot")
    };
    internal static void Refresh(GameItem item)
    {
        MachineInfo? info;
        try { info = Read(item); }
        catch
        {
            // A failed load must revoke any old eligibility before reporting the bad record.
            ComponentNative.SetTradeProperties(item, false, false);
            item.DisableTag(AssemblerClients.PurchaseTag, false);
            item.DisableTag(UpperBuyerClients.PurchaseTag, false);
            throw;
        }
        if (info == null) return;
#if FORMAL_R04
        if (ServerRoomMachine.IsKind(info.Kind))
        {
            var dedicated = ServerRoomMachine.Assess(info);
            if (dedicated.Intact) item.DisableTag(ComponentCatalog.BrokenTag, false);
            else item.EnableTag(ComponentCatalog.BrokenTag, false);
            item.DisableTag("BROKEN_MACHINE", false); item.EnableTag("IGNORE_CHILD_VALUE", false);
            item.lateUnitValue = 0; item.SetValue(ServerRoomMachine.Value(info));
            ComponentNative.SetTradeProperties(item, false, false);
            item.RemoveItemFeatureByID(CaseEconomy.MachinePriceFeatureId);
            if (!ServerRoomMachine.TryDefinition(info.Body.Identifier, out var definition))
                throw new InvalidOperationException("专用机器型号不存在。");
            var dedicatedName = ServerRoomHardware.Name(definition);
            item.identifierName = dedicatedName; item.SetName(dedicatedName);
            var description = LanguageText.Get("serverroom.item.assembled_description", info.Parts.Count,
                LanguageText.Get(dedicated.CanRun ? "serverroom.item.ready" : "serverroom.item.incomplete"));
            item.shortDescription = description; item.longDescription = description;
            AssemblerTrading.RefreshPurchaseEligibility(item);
            return;
        }
#endif
        var assessment = AssessValidated(info);
        MachineBenchmarkRecord.PersistNative(item, info);
        var broken = Broken(info); var spec = ComponentCatalog.Find(item.identifier)!;
        if (broken) item.EnableTag(ComponentCatalog.BrokenTag, false); else item.DisableTag(ComponentCatalog.BrokenTag, false);
        // Internal faults are not sealed loot crates or broken native machines.
        item.DisableTag("BROKEN_MACHINE", false); item.DisableTag(CaseUnboxing.LockedTagName, false);
        item.EnableTag("IGNORE_CHILD_VALUE", false); item.lateUnitValue = 0;
        var name = ComponentItemText.Name(spec) + Text("assembled_name"); item.identifierName = name; item.SetName(name);
        item.shortDescription = item.longDescription = AssembledDescription(ComponentItemText.Description(spec), info, assessment);
        if (info.Kind == Case) CaseEconomy.EvaluateCase(item, new WorkroomMachineFacts.Facts(info, assessment));
        else
        {
            ComponentNative.SetTradeProperties(item, assessment.HighEnd, assessment.HighContraband);
            item.SetValue(Value(info));
            AssemblerTrading.RefreshLowerForWorkroom(item);
            UpperBuyerTrading.RefreshPurchaseEligibilityForWorkroom(item);
        }
    }
    internal static string AssembledDescription(string description, MachineInfo info, Assessment assessment)
    {
        var text = description + "\n" + Text("contents_info", info.Parts.Count,
            LanguageText.Get("workroom.machine.tier_display", ConfigurationTier(info))) + "\n" + DetectionText(assessment);
        var purchase = ComputerPurchaseDescription.Describe(info, assessment);
        if (purchase.Length != 0) text += "\n" + purchase;
        if (info.Kind == Case) text += "\n" + MachineBenchmark.Describe(info, assessment);
        return text;
    }

    internal static MachineInfo CreateDraft(string family, WorkroomItemCodec.Snapshot body, IEnumerable<WorkroomStorageState.Record> records)
    {
        var draft = new MachineInfo { Version = 3, Kind = family, Body = body };
        foreach (var record in records)
        {
            var slots = Kinds(family).SelectMany(kind => Enumerable.Range(0, MaxCount(family, kind))
                .Select(index => (Kind: kind, Index: index))).Where(slot => Slot(family, slot.Kind, slot.Index) == record.Slot).ToList();
            if (slots.Count != 1) throw new InvalidOperationException("机器预览槽位无效。");
            draft.Parts.Add(new Installed { Kind = slots[0].Kind, Index = slots[0].Index, Item = record.Item });
        }
        return draft;
    }
    internal static long MaximumMachineValue(int tier)
    {
        return MachineLayout.MaximumValue(tier,
            ComponentCatalog.ValueFor(Array.Find(ComponentCatalog.All, type => type.IsCase)!, tier, false),
            ComponentCatalog.ValueFor(Array.Find(ComponentCatalog.All, type => type.Tag == ComponentCatalog.MotherboardTag)!, tier, false), kind =>
            {
                if (kind == "cpu") return ComponentCatalog.ModelsFor(Array.Find(ComponentCatalog.All, type => type.Tag == ComponentCatalog.CpuTag)!, tier).Max(model => model.Value(false));
                var template = WorkroomComponentTemplates.All.FirstOrDefault(type => type.Key == kind);
                return template == null ? ComponentCatalog.ValueFor(Array.Find(ComponentCatalog.All, type => type.Tag == TypeTag(kind))!, tier, false) :
                    WorkroomComponentTemplates.MaximumWholeValue(template, tier);
            });
    }
}
