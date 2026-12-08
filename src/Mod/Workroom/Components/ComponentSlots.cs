using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

// Native slot facts and snapshot-to-slot data mapping. Commands belong to the driver runtimes.
internal static partial class WorkroomComponentAssembly
{
    internal static WorkroomStorageState.Record? At(string slot) => (WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).State.FindSlot(slot);
    // Retain the existing caller API as a session-presence flag; a body has no tier.
    internal static int BoardTier(string family) => At(family + ".body") is { } body &&
        WorkroomComponentTemplates.TryPart(body.Item.Identifier, out var template, out var kind, out _) && template.Key == family && kind == "body" ? 1 : 0;
    internal static int SlotCount(WorkroomComponentTemplates.Template template, string kind)
    {
        return BoardTier(template.Key) > 0 ? template.MaxCount(kind) : kind == "body" ? 1 : 0;
    }
    internal static IEnumerable<string> Slots(WorkroomComponentTemplates.Template template, bool visibleOnly = false)
    {
        foreach (var kind in template.Kinds)
            for (var i = 0; i < (visibleOnly ? SlotCount(template, kind) : template.MaxCount(kind)); i++)
                yield return Slot(template, kind, i);
    }
    internal static bool ValidSlot(string slot) => WorkroomMachineAssembly.ValidSlot(slot) || slot == Disassembly || slot == EntryBoard || WorkroomComponentTemplates.All.Any(template => Slots(template).Contains(slot));
    internal static bool Ready(long epoch) => (WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).State.Ready && (WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).State.Epoch == epoch && !(WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).Busy && !(WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).CandidateCleanupPending;
    internal static void Notice(RoomAudioRuntime? audio, string key, params object[] args)
    { (WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).NotifyText(WorkroomComponentTemplates.Text(key, args)); audio?.Notice(key); }
    private static bool ProcessingItem(WorkroomItemCodec.Snapshot item) => CollectionRepair.IsTarget(item) ||
        !CollectionProtection.Contains(item) && WorkroomItemCodec.CanUseOne(item) &&
        (WorkroomComponentTemplates.TryWhole(item.Identifier, out _, out _, out _) || WorkroomComponentTemplates.TryPart(item.Identifier, out _, out _, out _) ||
            ItemSnapshotFacts.WholeRecyclingTarget(item));
    internal static bool Accepts(string slot, WorkroomItemCodec.Snapshot item)
        => slot != EntryBoard && Accepts(slot, item, (WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).State.FindSlot);
    internal static bool Accepts(string slot, WorkroomItemCodec.Snapshot item, Func<string, WorkroomStorageState.Record?> find)
    {
        if (WorkroomMachineAssembly.ValidSlot(slot)) return WorkroomMachineAssembly.Accepts(slot, item, find);
        if (!ValidSlot(slot) || find(slot) != null || !WorkroomItemCodec.CanUseOne(item)) return false;
        if (slot == Disassembly) return ProcessingItem(item);
        return AcceptsPart(slot, item, find);
    }

    // Read-only ranking; quantities do not multiply a unit's capacity or tier.
    internal static bool Intact(WorkroomItemCodec.Snapshot item) => !ItemSnapshotFacts.SnapshotBroken(item) && ComponentCatalog.Find(item.Identifier)?.Broken != true &&
        item.Nodes.All(node => node.SlotItems.All(Intact) && (node.Composition == null || node.Composition.All(Intact)) &&
            (node.Machine == null || Intact(node.Machine.Body) && node.Machine.Parts.All(part => Intact(part.Item))));
    internal static int Configuration(WorkroomItemCodec.Snapshot item) => item.Nodes[0].Machine is { } machine ?
        WorkroomMachineAssembly.ConfigurationTier(machine) : item.Nodes[0].Composition is { } parts ?
        WorkroomComponentParts.EffectiveTier(parts) : WorkroomComponentTemplates.TryPart(item.Identifier, out var family, out var kind, out var tier) ?
        (family.PerformanceKind(kind) ? tier : 0) : CollectionHardwareProfiles.TryComponent(item.Identifier, out var profile) ? profile.Tier : ComponentCatalog.Find(item.Identifier)?.Tier ?? 0;
    internal static long Capacity(WorkroomItemCodec.Snapshot item)
    {
        if (CollectionHardwareProfiles.TryComponent(item.Identifier, out var profile)) return profile.MemoryGB;
        long capacity = item.Nodes.Sum((WorkroomItemCodec.Node node) => (long)(node.Part?.CapacityGB ?? 0) +
            (node.Composition?.Sum(Capacity) ?? 0L) +
            (node.Machine?.Parts.Sum((WorkroomMachineAssembly.Installed part) => Capacity(part.Item)) ?? 0L));
        // Untouched whole items have no explicit composition until first split.
        if (item.Nodes[0].Composition == null && item.Nodes[0].Machine == null &&
            WorkroomComponentTemplates.TryWhole(item.Identifier, out var family, out var tier, out _))
            capacity = ComponentCatalog.Find(item.Identifier)!.Model.Gpu?.StandardMemoryGB ??
                family.Kinds.Sum(kind => (long)family.DefaultCount(kind, tier) * WorkroomComponentTemplates.DefaultPart(family, kind, tier).CapacityGB);
        return capacity;
    }
    internal static void FillSlot(List<WorkroomStorageState.Record> next, Dictionary<string, WorkroomStorageState.Record> staged,
        WorkroomStorageState.Record record, string slot, int? orientation = null, WorkroomStorageState.Origin? returnTo = null)
    {
        if (record.Item.Count != 1) throw new InvalidOperationException("装配只支持独立单件。");
        var item = record.Item;
        if (orientation is { } turn) item = WorkroomItemCodec.Reorient(item, turn);
        PlacementRecords.FillSlot(next, staged, record, slot, item, returnTo);
    }
    internal static void ValidateSlots(List<WorkroomStorageState.Record> records)
    {
        WorkroomMachineAssembly.ValidateSlots(records);
        var staged = records.Where(record => record.Place == "slot" && !WorkroomMachineAssembly.ValidSlot(record.Slot)).ToList();
        foreach (var record in staged)
        {
            if (!ValidSlot(record.Slot) || record.Item.Count != 1) throw new InvalidOperationException("装配槽记录无效。");
            if (record.Slot == Disassembly)
            { if (!ProcessingItem(record.Item)) throw new InvalidOperationException("处理槽类别无效。"); continue; }
            if (!WorkroomComponentTemplates.TryPart(record.Item.Identifier, out var family, out var kind, out _) ||
                record.Item.Nodes.Count != 1 || record.Item.Nodes[0].SlotItems.Count != 0 || record.Item.Nodes[0].Composition != null)
                throw new InvalidOperationException("装配槽只能保存叶子子件。");
            if (record.Slot == EntryBoard) { if (kind != "body") throw new InvalidOperationException("入口只能保存通用机体。"); continue; }
            var body = staged.FirstOrDefault(value => value.Slot == Slot(family, "body"));
            if (body == null || !WorkroomComponentTemplates.TryPart(body.Item.Identifier, out var bt, out var bk, out _) || bt != family || bk != "body" ||
                !Enumerable.Range(0, family.MaxCount(kind)).Any(i => record.Slot == Slot(family, kind, i)))
                throw new InvalidOperationException("部件类别或槽位数量与通用机体不符。");
        }
    }
    internal const string Disassembly = "entry.disassembly", EntryBoard = "entry.body";
    internal static string Slot(WorkroomComponentTemplates.Template family, string kind, int index = 0) =>
        ComponentRecipes.Slot(family.Rule, kind, index);
    internal static IEnumerable<string> RecipeSlots(WorkroomComponentTemplates.Template family) => ComponentRecipes.Slots(family.Rule);
    internal static bool AcceptsPart(string slot, WorkroomItemCodec.Snapshot item, Func<string, WorkroomStorageState.Record?> find)
    {
        if (!WorkroomComponentTemplates.TryPart(item.Identifier, out var family, out _, out _)) return false;
        var staged = RecipeSlots(family).Select(find).Where(record => record != null)
            .Select(record => ComponentFacts.Part(record!.Item, record.Slot)).ToArray();
        return ComponentAssembly.AcceptsSlot(slot, ComponentFacts.Part(item), staged);
    }
    internal static bool CanAssemble(WorkroomComponentTemplates.Template family) => CanAssemble(family, At);
    internal static bool CanAssemble(WorkroomComponentTemplates.Template family, Func<string, WorkroomStorageState.Record?> find) =>
        ComponentAssembly.CanAssemble(family.Key, RecipeSlots(family).Select(find).Where(record => record != null)
            .Select(record => ComponentFacts.Part(record!.Item, record.Slot)).ToArray());
}
