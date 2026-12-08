using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace PCExpansion;

/// <summary>专用机沿用 V3 单树封套；这里只处理保存的实物，不操作现金或原生库存。</summary>
internal static class ServerRoomMachine
{
    internal const string Mining = "mining", Server = "server";

    // The native definition enriches the single pure slot catalog with the
    // existing economy's prices. It owns no session or publication state.
    internal sealed class Definition
    {
        internal readonly ServerRoomMachineCatalog.Model Model;
        internal Definition(ServerRoomMachineCatalog.Model model)
        {
            Model = model;
            BaseValue = model.Identifier == ServerRoomMachineCatalog.DoctorProduction ? 20000 :
                model.DoctorBody ? 0 : HardwareEconomyPrices.DedicatedBody(model.Kind, model.Tier);
        }
        internal string Identifier => Model.Identifier;
        internal string Kind => Model.Kind;
        internal int Tier => Model.Tier;
        internal long BaseValue { get; }
        internal int GpuSlots => Model.GpuSlots;
        internal int CpuSlots => Model.CpuSlots;
        internal int RamSlots => Model.RamSlots;
        internal int Slots(string kind) => Model.Slots(kind);
    }
    private static readonly IReadOnlyList<Definition> definitions =
        Array.AsReadOnly(ServerRoomMachineCatalog.Ordinary.Select(model => new Definition(model)).ToArray());
    internal static Definition Production { get; } = new(ServerRoomMachineCatalog.Production);
    private static readonly IReadOnlyDictionary<string, Definition> byId = definitions.Append(Production).Concat(
        new[] { ServerRoomMachineCatalog.Doctor, ServerRoomMachineCatalog.Doctor + "_broken" }.Select(identifier =>
        {
            ServerRoomMachineCatalog.TryFind(identifier, out var model); return new Definition(model);
        })).ToDictionary(definition => definition.Identifier, StringComparer.Ordinal);
    internal static IReadOnlyList<Definition> Definitions => definitions;
    internal static bool IsKind(string? kind) => ServerRoomMachineCatalog.IsKind(kind);
    internal static bool TryDefinition(string? identifier, out Definition definition)
    {
        if (identifier != null && byId.TryGetValue(identifier, out var found)) { definition = found; return true; }
        definition = null!; return false;
    }
    internal static Definition DefinitionFor(string kind, int tier) => definitions.FirstOrDefault(d => d.Kind == kind && d.Tier == tier)
        ?? throw new InvalidOperationException("专用机器类型或档位无效。");

    internal static void ValidateInfo(WorkroomMachineAssembly.MachineInfo info, string identifier, int identity)
    {
        if (info == null || info.Version != 3 || !IsKind(info.Kind) || !TryDefinition(identifier, out var definition) ||
            info.Kind != definition.Kind || info.Parts == null)
            throw new InvalidOperationException("专用机器封套无效。");
        // Reject any nested machine before invoking Codec.Validate: a body cannot
        // refer back to this envelope, and a GPU/RAM composition contains leaves.
        var body = Single(info.Body);
        if (info.Body.Identifier != identifier || body.UniqueId != identity || body.Machine != null ||
            body.Composition != null || body.Part != null || body.SlotItems.Count != 0 || HasAssemblyTag(body))
            throw new InvalidOperationException("专用机器本体不是独立裸箱。");
        WorkroomItemCodec.Validate(info.Body);
        if (CollectionHardwareProfiles.IsDoctorBody(identifier) && SnapshotBroken(info.Body) && info.Parts.Count != 0)
            throw new InvalidOperationException("破损博士机体不能安装配件。");
        if (info.Parts.Any(part => part == null) || !ServerRoomRackRules.ValidSlots(definition.Model,
                info.Parts.Select(part => new ServerRoomRackRules.Slot(part.Kind, part.Index))))
            throw new InvalidOperationException("专用机器插槽无效或重复。");
        foreach (var installed in info.Parts) ValidateComponent(installed.Kind, installed.Item, info.Kind);
        if (!ServerRoomRackRules.UniqueIdentities(WorkroomItemCodec.Identities(info.Body).Concat(
                info.Parts.SelectMany(part => WorkroomItemCodec.Identities(part.Item)))))
            throw new InvalidOperationException("专用机器内部物品身份重复。");
        _ = Value(info); // Includes overflow detection without adding market modifiers.
    }

    internal static void ValidateNode(WorkroomItemCodec.Node node)
    {
        if (node == null || node.Machine == null || !IsKind(node.Machine.Kind))
            throw new InvalidOperationException("专用机器快照缺少封套。");
        ValidateInfo(node.Machine, node.Identifier, node.UniqueId);
        if (node.Composition != null || node.Part != null || node.SlotItems == null || node.SlotItems.Count != 0 ||
            !WorkroomMachineAssembly.ActiveTag(node, WorkroomMachineAssembly.Tag))
            throw new InvalidOperationException("专用机器快照与 V3 标签不一致。");
        ValidateAssemblyReferences(node);
        if (node.Scalars == null || !node.Scalars.TryGetValue("unitCount", out var count) || count.Value<int>() != 1 ||
            !node.Scalars.TryGetValue("unitValue", out var value) || value.Value<long>() != Value(node.Machine))
            throw new InvalidOperationException("专用机器快照数量或价格与组成不符。");
    }

    private static WorkroomItemCodec.Node Single(WorkroomItemCodec.Snapshot item)
    {
        if (item == null || item.Count != 1 || item.Value < 0 || item.Nodes == null || item.Nodes.Count != 1 ||
            item.Nodes[0] == null || item.Nodes[0].Identifier != item.Identifier || item.Nodes[0].SlotItems == null)
            throw new InvalidOperationException("专用机器使用的实物快照无效。");
        return item.Nodes[0];
    }

    private static void ValidateAssemblyReferences(WorkroomItemCodec.Node node)
    {
        Check(WorkroomMachineAssembly.Tag, node.Machine != null, "@pc.snapshot.machine.v3");
        Check(WorkroomComponentParts.CompositionTag, node.Composition != null, "@pc.snapshot.composition.v3");
        Check(WorkroomCrateContents.Tag, node.SlotItems.Count != 0, "@pc.snapshot.crate.v1");
        void Check(string tag, bool has, string reference)
        {
            var active = Active(node.State, tag);
            if (has != active || active && !Matches(node.State, tag, reference) ||
                Active(node.ModifiedState, tag) && (!has || !Matches(node.ModifiedState, tag, reference)))
                throw new InvalidOperationException("专用机器装配引用与内部件记录不一致。");
        }
        bool Matches(Dictionary<string, Dictionary<string, JToken>> state, string tag, string expected) =>
            state.TryGetValue(tag, out var fields) && fields.TryGetValue("internalValueString", out var raw) &&
            raw.Type == JTokenType.String && raw.Value<string>() == expected;
    }

    private static bool HasAssemblyTag(WorkroomItemCodec.Node node) =>
        Active(node.State, WorkroomMachineAssembly.Tag) || Active(node.ModifiedState, WorkroomMachineAssembly.Tag);
    private static bool Active(Dictionary<string, Dictionary<string, JToken>>? state, string tag) =>
        state != null && state.TryGetValue(tag, out var fields) && fields != null &&
        fields.TryGetValue("valueEnabled", out var enabled) && enabled.Type == JTokenType.Boolean && enabled.Value<bool>();

    private static void ValidateComponent(string kind, WorkroomItemCodec.Snapshot item, string machineKind)
    {
        var node = Single(item);
        var spec = ComponentCatalog.FindSaved(item.Identifier);
        var facts = DescribePart(item, spec?.Owner.Tag, spec?.Tier ?? 0, true);
        if (!ServerRoomRackRules.ValidComponent(facts, kind, machineKind))
            throw new InvalidOperationException("专用机器只接受对应完整配件，收藏品须完好且支持该插槽。");
        if (node.Composition is { } composition)
        {
            if (composition.Count == 0) throw new InvalidOperationException("完整配件的组成为空。");
            foreach (var part in composition)
            {
                var leaf = Single(part);
                if (leaf.Machine != null || leaf.Composition != null || leaf.SlotItems.Count != 0 || HasAssemblyTag(leaf))
                    throw new InvalidOperationException("专用机器配件的组成不是叶子件。");
            }
            WorkroomComponentParts.ValidateComposition(composition);
            if (WorkroomComponentParts.EffectiveTier(composition) != facts.Tier ||
                composition.Aggregate(0L, (sum, part) => checked(sum + part.Value)) != item.Value)
                throw new InvalidOperationException("专用机器配件身份或价格与真实组成不符。");
        }
        WorkroomItemCodec.Validate(item);
    }

    internal static ServerRoomRackRules.Part PartFacts(WorkroomItemCodec.Snapshot item, bool inspectCondition = true)
    {
        // New installations and operating assessments need an active model.
        var spec = ComponentCatalog.Find(item.Identifier);
        return DescribePart(item, spec?.Owner.Tag, spec?.Tier ?? 0, inspectCondition);
    }

    private static ServerRoomRackRules.Part DescribePart(WorkroomItemCodec.Snapshot item, string? tag, int tier, bool inspectCondition)
    {
        var node = item.Nodes.Count == 1 ? item.Nodes[0] : null;
        var profile = CollectionHardwareProfiles.TryComponent(item.Identifier, out var found) ? found : null;
        var coprocessor = item.Identifier == ServerRoomMiningModel.ArrayCoprocessor;
        var kind = profile?.Kind ?? (coprocessor || tag == ComponentCatalog.GpuTag ? "gpu" :
            tag == ComponentCatalog.CpuTag ? "cpu" : tag == ComponentCatalog.RamTag ? "ram" : "");
        var collection = CollectionCatalog.Find(item.Identifier) != null;
        return new ServerRoomRackRules.Part(kind, item.Count, item.Nodes.Count, profile?.Tier ?? (coprocessor ? 1 : tier),
            !inspectCondition || IntactComponent(item), node?.Part != null, node?.Machine != null, node?.SlotItems.Count ?? 0,
            node != null && HasAssemblyTag(node), collection, node?.Composition != null, !collection && !coprocessor);
    }
    internal static long Value(WorkroomMachineAssembly.MachineInfo info)
    {
        if (info == null || info.Body == null || info.Parts == null)
            throw new InvalidOperationException("专用机器缺少保存价值。");
        return ServerRoomRackRules.Value(info.Body.Value, info.Parts.Select(part => part?.Item == null
            ? throw new InvalidOperationException("专用机器配件保存价值无效。") : part.Item.Value));
    }

    internal static long SaleValue(WorkroomMachineAssembly.MachineInfo info) =>
        ServerRoomRackRules.Value(info.Body.Value, info.Parts.Select(part => WorkroomMachineAssembly.SaleValue(part.Item)));

    private static bool SnapshotBroken(WorkroomItemCodec.Snapshot item) => ItemSnapshotFacts.SnapshotBroken(item) || ComponentCatalog.Find(item.Identifier)?.Broken == true ||
        item.Nodes.Any(node => Active(node.State, ComponentCatalog.BrokenTag) || Active(node.ModifiedState, ComponentCatalog.BrokenTag) ||
            Active(node.State, "BROKEN_MACHINE") || Active(node.ModifiedState, "BROKEN_MACHINE") || node.Part?.Broken == true ||
            node.Composition?.Any(SnapshotBroken) == true);
    internal static bool IntactComponent(WorkroomItemCodec.Snapshot item) => !SnapshotBroken(item);
    internal static bool Broken(WorkroomMachineAssembly.MachineInfo info) =>
        SnapshotBroken(info.Body) || info.Parts.Any(part => SnapshotBroken(part.Item));

    internal static List<CaseEconomy.PartRecord> Flatten(WorkroomMachineAssembly.MachineInfo info) => FlattenCore(info, false);
    internal static List<CaseEconomy.PartRecord> FlattenSale(WorkroomMachineAssembly.MachineInfo info) => FlattenCore(info, true);

    private static List<CaseEconomy.PartRecord> FlattenCore(WorkroomMachineAssembly.MachineInfo info, bool sale)
    {
        ValidateInfo(info, info.Body.Identifier, info.Body.Nodes[0].UniqueId);
        return info.Parts.Select(part =>
        {
            var value = sale ? WorkroomMachineAssembly.SaleValue(part.Item) : part.Item.Value;
            if (CollectionHardwareProfiles.TryComponent(part.Item.Identifier, out var profile))
                return new CaseEconomy.PartRecord(profile.Kind == "gpu" ? ComponentCatalog.GpuTag : ComponentCatalog.CpuTag,
                    profile.Tier, SnapshotBroken(part.Item), value);
            if (part.Item.Identifier == ServerRoomMiningModel.ArrayCoprocessor)
                return new CaseEconomy.PartRecord(ServerRoomMiningModel.ArrayCoprocessor, 1, SnapshotBroken(part.Item), value);
            var spec = ComponentCatalog.FindSaved(part.Item.Identifier)!.Value;
            var tier = part.Item.Nodes[0].Composition is { } composition ? WorkroomComponentParts.EffectiveTier(composition) : spec.Tier;
            return new CaseEconomy.PartRecord(spec.Owner.Tag, tier, SnapshotBroken(part.Item), value);
        }).ToList();
    }

    internal static ServerRoomRackRules.Assessment Assess(WorkroomMachineAssembly.MachineInfo info)
    {
        ValidateInfo(info, info.Body.Identifier, info.Body.Nodes[0].UniqueId);
        return AssessValidated(info);
    }

    // Use after reading and validating this same machine record.
    internal static ServerRoomRackRules.Assessment AssessValidated(WorkroomMachineAssembly.MachineInfo info) =>
        AssessParts(info, PartsAvailable(info));

    // A validated server may still hold a published CPU that is no longer installable.
    internal static bool PartsAvailable(WorkroomMachineAssembly.MachineInfo? info) =>
        info == null || ComponentCatalog.AmdEnabled || info.Parts.All(part => part.Kind != "cpu" || PartFacts(part.Item, false).Kind == "cpu");

    internal static ServerRoomRackRules.Assessment AssessParts(WorkroomMachineAssembly.MachineInfo info, bool available) =>
        ServerRoomRackRules.Assess(info.Kind, IntactComponent(info.Body),
            info.Parts.Select(part => (part.Item.Identifier == ServerRoomMiningModel.ArrayCoprocessor
                ? ServerRoomMiningModel.ArrayCoprocessor : part.Kind, IntactComponent(part.Item))), available);
}
