using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

// Native snapshot classification and existing staging coordination.
internal static partial class WorkroomMachineAssembly
{
    internal static string MainSlot(string family) => MachineLayout.MainSlot(family);
    internal static string Slot(string family, string kind, int index = 0) => MachineLayout.Slot(family, kind, index);
    internal static string[] Kinds(string family) => MachineLayout.Kinds(family);
    internal static int Count(string family, string kind, int tier) => MachineLayout.Count(family, kind, tier);
    internal static int MaxCount(string family, string kind) => MachineLayout.Count(family, kind, 5);
    internal static string Text(string key, params object[] args) => LanguageText.Get("workroom.machine." + key, args);
    internal static WorkroomStorageState.Record? At(string slot) => WorkroomComponentAssembly.At(slot);
    internal static WorkroomItemCodec.Snapshot? Body(string family) => At(MainSlot(family))?.Item;
    internal static bool Ready(long epoch) => WorkroomComponentAssembly.Ready(epoch);
    internal static bool IsBody(string family, WorkroomItemCodec.Snapshot item) => item.Count == 1 && item.Nodes.Count == 1 &&
        item.Nodes[0].Identifier == item.Identifier &&
        ComponentCatalog.Find(item.Identifier)?.Owner.Tag == (family == Motherboard ? ComponentCatalog.MotherboardTag : ComponentCatalog.CaseTag);
    internal static int BodyTier(string family) => Body(family) is { } body && IsBody(family, body) ? ComponentCatalog.Find(body.Identifier)!.Tier : 0;
    internal static IEnumerable<string> Slots(string family, bool visibleOnly = false)
    {
        yield return MainSlot(family);
        foreach (var kind in Kinds(family)) for (var i = 0; i < (visibleOnly ? Count(family, kind, BodyTier(family)) : MaxCount(family, kind)); i++)
            yield return Slot(family, kind, i);
    }
    internal static bool ValidSlot(string slot) => new[] { Motherboard, Case }.Any(family => Slots(family).Contains(slot));
    private static string? FamilyOfSlot(string slot) => new[] { Motherboard, Case }.FirstOrDefault(family => Slots(family).Contains(slot));
    internal static bool Sealed(WorkroomItemCodec.Snapshot item) => item.Nodes[0].State.ContainsKey(CaseUnboxing.LockedTagName) &&
        ActiveTag(item.Nodes[0], CaseUnboxing.LockedTagName);
    internal static bool ActiveTag(WorkroomItemCodec.Node node, string key)
    {
        if (!node.State.TryGetValue(key, out var fields)) return false;
        return fields.TryGetValue("valueEnabled", out var active) && active.Type == JTokenType.Boolean && active.BoolValue();
    }
    internal static bool Bare(WorkroomItemCodec.Snapshot item) => item.Nodes[0].Machine == null && item.Nodes[0].SlotItems.Count == 0 && !Sealed(item);
    internal static bool Matches(string kind, WorkroomItemCodec.Snapshot item) =>
        MatchesPart(kind, item, ComponentCatalog.Find(item.Identifier)?.Owner.Tag);

    private static bool MatchesPart(string kind, WorkroomItemCodec.Snapshot item, string? componentTag)
    {
        if (CollectionCatalog.Find(item.Identifier) != null)
            return kind == "gpu" && CollectionHardwareProfiles.CanInstall(item.Identifier, kind, Motherboard) &&
                !ItemSnapshotFacts.SnapshotBroken(item) && WorkroomItemCodec.IsUnassembledSingle(item);
        if (componentTag == null || item.Count != 1 || item.Nodes.Count != 1 || item.Nodes[0].Identifier != item.Identifier) return false;
        var tag = TypeTag(kind);
        return componentTag == tag &&
            item.Nodes[0].SlotItems.Count == 0 && (kind == Motherboard || item.Nodes[0].Machine == null);
    }
    internal static bool WrongPlatform(WorkroomItemCodec.Snapshot? board, WorkroomItemCodec.Snapshot item) =>
        ComponentCatalog.AmdEnabled && board != null && ComponentCatalog.Find(board.Identifier) is { Owner.Tag: ComponentCatalog.MotherboardTag } boardSpec &&
        ComponentCatalog.Find(item.Identifier) is { Owner.Tag: ComponentCatalog.CpuTag } cpu &&
        !ComponentCatalog.Compatible(boardSpec.Model, cpu.Model);

    internal static string TypeTag(string kind) => kind switch { "cpu" => ComponentCatalog.CpuTag, "cooler" => ComponentCatalog.CoolerTag, "gpu" => ComponentCatalog.GpuTag,
        "ram" => ComponentCatalog.RamTag, "motherboard" => ComponentCatalog.MotherboardTag, "psu" => ComponentCatalog.PsuTag,
        "fan" => ComponentCatalog.FanTag, "ssd" => ComponentCatalog.HddTag, _ => "" };
    internal static bool Accepts(string slot, WorkroomItemCodec.Snapshot item)
        => Accepts(slot, item, (WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).State.FindSlot);
    internal static readonly string CpuSlot = MachineLayout.Slot(Motherboard, "cpu");
    internal static string CpuSlotRefusal(WorkroomItemCodec.Snapshot item, Func<string, WorkroomStorageState.Record?> find)
    {
        if (!Matches("cpu", item) || find(MainSlot(Motherboard))?.Item is not { } board || !IsBody(Motherboard, board) || !Bare(board))
            return "incompatible";
        if (WrongPlatform(board, item)) return "platform_mismatch";
        return find(CpuSlot) == null ? "" : "incompatible";
    }
    internal static bool Accepts(string slot, WorkroomItemCodec.Snapshot item, Func<string, WorkroomStorageState.Record?> find)
    {
        if (slot == CpuSlot) return CpuSlotRefusal(item, find).Length == 0;
        var family = FamilyOfSlot(slot); if (family == null || find(slot) != null) return false;
        if (slot == MainSlot(family)) return IsBody(family, item) && !Slots(family).Any(s => find(s) != null);
        if (find(MainSlot(family))?.Item is not { } body || !IsBody(family, body) || !Bare(body)) return false;
        return Kinds(family).Any(kind => Matches(kind, item) && Enumerable.Range(0, Count(family, kind, ComponentCatalog.Find(body.Identifier)!.Tier)).Any(i => slot == Slot(family, kind, i)));
    }
    internal static void ValidateSlots(List<WorkroomStorageState.Record> records)
    {
        var staged = records.Where(r => r.Place == "slot" && r.Slot.StartsWith("machine.", StringComparison.Ordinal)).ToList();
        foreach (var record in staged)
        {
            var family = FamilyOfSlot(record.Slot) ?? throw new InvalidOperationException("机器槽位无效。");
            var body = staged.FirstOrDefault(r => r.Slot == MainSlot(family));
            if (body == null || body.Item.Count != 1 || body.Item.Nodes.Count != 1 || body.Item.Nodes[0].Identifier != body.Item.Identifier ||
                ComponentCatalog.FindSaved(body.Item.Identifier) is not { } bodySpec ||
                bodySpec.Owner.Tag != (family == Motherboard ? ComponentCatalog.MotherboardTag : ComponentCatalog.CaseTag))
                throw new InvalidOperationException("机器缺少对应本体。");
            if (record == body) continue;
            var part = ComponentCatalog.FindSaved(record.Item.Identifier);
            var wrongPlatform = record.Slot == CpuSlot && body.Item.Identifier.StartsWith(ComponentCatalog.AmdBoardPrefix, StringComparison.Ordinal) !=
                record.Item.Identifier.StartsWith(ComponentCatalog.AmdCpuPrefix, StringComparison.Ordinal);
            if (wrongPlatform || !Bare(body.Item) || !Kinds(family).Any(kind => MatchesPart(kind, record.Item, part?.Owner.Tag) &&
                Enumerable.Range(0, Count(family, kind, bodySpec.Tier)).Any(i => record.Slot == Slot(family, kind, i))))
                throw new InvalidOperationException("机器安装件与本体槽位不符。");
        }
    }
}
