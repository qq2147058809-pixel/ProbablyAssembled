using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

internal sealed class PlacementStageView
{
    internal readonly PlacementDestination Target;
    internal readonly string Family, Slot;
    internal readonly PartProcessingMode ProcessingMode;
    internal readonly bool RepairMachine;
    internal PlacementStageView(StagingRoute route, PartProcessingMode mode)
    { Target = route.Destination; Family = route.Family; Slot = route.Slot; ProcessingMode = mode; RepairMachine = route.Repair; }
}

internal sealed partial class PlacementAdapter
{
    internal bool CanRouteBody(WorkroomItemCodec.Snapshot item)
    {
        var expected = State.Epoch; var revision = State.Revision;
        if (!WorkroomComponentAssembly.Ready(expected) || !WorkroomItemCodec.CanUseOne(item) ||
            !WorkroomComponentTemplates.TryPart(item.Identifier, out var family, out var kind, out _) || kind != "body" ||
            item.Nodes.Count != 1 || item.Nodes[0].SlotItems.Count != 0 || item.Nodes[0].Composition != null || item.Nodes[0].Machine != null ||
            State.FindSlot(WorkroomComponentAssembly.Slot(family, "body")) != null) return false;
        var sources = State.Items.Where(record => record.Place == "room" && record.Item.Identifier == item.Identifier &&
            record.Item.Nodes.Count == 1 && record.Item.Nodes[0].UniqueId == item.Nodes[0].UniqueId).Take(2).ToArray();
        if (sources.Length != 1) return false;
        var slots = StagingRules.ComponentModeSlots();
        var returning = State.Items.Where(record => record.Place == "slot" && slots.Contains(record.Slot)).ToArray();
        return ReturnPlanner.CanReturn(returning, sources[0].Id) && Available(expected) && State.Revision == revision;
    }

    internal bool TryPlan(string id, long expected, int orientation, PlacementSurface surface,
        out PlacementStageView? view, out string failure) =>
        BuildStage(id, expected, orientation, surface, true, out view, out _, out _, out failure);

    internal bool TryStage(PlacementRuntime runtime, string id, long expected, int orientation, PlacementSurface surface,
        out PlacementStageView? view, out string failure)
    {
        if (!BuildStage(id, expected, orientation, surface, false, out view, out var incoming, out var selected, out failure)) return false;
        if (!SessionCurrent) { failure = "workroom.mat.changed"; return false; }
        var result = StageWithReturns(runtime, incoming!, view!.Slot, selected, expected, orientation,
            PlacementRecords.Remember(incoming!), out var reason);
        failure = result ? "" : "workroom.mat." + (reason == "return_full" ? "full" : reason == "changed" ? "changed" : "unavailable");
        return result;
    }

    private bool BuildStage(string id, long expected, int orientation, PlacementSurface surface, bool validatePose,
        out PlacementStageView? view, out WorkroomStorageState.Record? incoming,
        out WorkroomStorageState.Record[] selected, out string failure)
    {
        view = null; incoming = null; selected = Array.Empty<WorkroomStorageState.Record>();
        failure = "workroom.mat.unavailable";
        if (!Available(expected)) return false;
        incoming = State.Find(id);
        if (incoming?.Place != "room") { failure = "workroom.mat.source"; return false; }
        if (orientation < 0 || orientation > 3) { failure = "workroom.mat.invalid"; return false; }
        var revision = State.Revision; var item = incoming.Item;
        var spec = ComponentCatalog.Find(item.Identifier);
        var whole = WorkroomComponentTemplates.TryWhole(item.Identifier, out var wholeFamily, out _, out _);
        var leaf = WorkroomComponentTemplates.TryPart(item.Identifier, out var family, out var kind, out var tier);
        var machineFamily = spec?.Owner.Tag == ComponentCatalog.MotherboardTag ? MachineLayout.Motherboard :
            spec?.Owner.Tag == ComponentCatalog.CaseTag ? MachineLayout.Case : "";
        var bare = item.Nodes.Count == 1 && item.Nodes[0].Machine == null && item.Nodes[0].Composition == null &&
            item.Nodes[0].SlotItems.Count == 0 && !WorkroomMachineAssembly.ActiveTag(item.Nodes[0], CaseUnboxing.LockedTagName);
        var facts = new StagingItemFacts(whole ? wholeFamily.Key : leaf ? family.Key : "", leaf ? kind : "", machineFamily,
            ComponentCatalog.IsDedicatedMachine(item.Identifier), whole,
            machineFamily.Length != 0 ? spec!.Broken && item.Broken : !WorkroomComponentAssembly.Intact(item),
            spec?.Owner.Tag == ComponentCatalog.CpuTag, bare, item.Count, spec?.Tier ?? tier, CollectionRepair.IsTarget(item));
        var open = new List<StagingRoute>();
        if (!whole && machineFamily.Length == 0 && !facts.Broken && (!leaf || kind != "body"))
        {
            if (surface == PlacementSurface.Components)
                foreach (var template in WorkroomComponentTemplates.All)
                    foreach (var slot in WorkroomComponentAssembly.Slots(template))
                        if (slot != WorkroomComponentAssembly.Slot(template, "body") && WorkroomComponentAssembly.Accepts(slot, item))
                            open.Add(new StagingRoute(PlacementDestination.ComponentAssembly, template.Key, slot));
            foreach (var machine in new[] { MachineLayout.Motherboard, MachineLayout.Case })
                foreach (var slot in MachineLayout.Slots(machine))
                    if (StagingRules.Matches(machine == MachineLayout.Motherboard ? PlacementDestination.Motherboard : PlacementDestination.Case, surface) &&
                        slot != MachineLayout.MainSlot(machine) && WorkroomMachineAssembly.Accepts(slot, item))
                        open.Add(new StagingRoute(machine == MachineLayout.Motherboard ? PlacementDestination.Motherboard : PlacementDestination.Case, machine, slot));
        }
        var route = StagingRules.Route(facts, surface, open);
        if (!route.Allowed) { failure = "workroom.mat." + route.Refusal; return false; }
        var returning = route.Destination == PlacementDestination.Processing || route.Destination == PlacementDestination.ComponentAssembly && leaf && kind == "body" ?
            StagingRules.ComponentModeSlots() : route.Destination == PlacementDestination.Motherboard || route.Destination == PlacementDestination.Case ?
            Expanded(new[] { route.Slot }) : new HashSet<string>(StringComparer.Ordinal);
        if (route.Destination == PlacementDestination.ComponentAssembly || route.Destination == PlacementDestination.Processing) returning.Add(WorkroomComponentAssembly.Disassembly);
        selected = State.Items.Where(record => record.Place == "slot" && returning.Contains(record.Slot)).ToArray();
        var removed = selected.Select(record => record.Id).ToHashSet(StringComparer.Ordinal);
        var next = State.Items.Where(record => !removed.Contains(record.Id)).ToList();
        var slots = next.Where(record => record.Place == "slot").ToDictionary(record => record.Slot, StringComparer.Ordinal);
        if (!WorkroomComponentAssembly.Accepts(route.Slot, item, value => slots.TryGetValue(value, out var record) ? record : null))
        { failure = "workroom.mat.no_slot"; return false; }
        if (validatePose) WorkroomItemCodec.Reorient(item, orientation);
        if (!ReturnPlanner.CanReturn(selected, incoming.Id)) { failure = "workroom.mat.full"; return false; }
        if (!Available(expected) || State.Revision != revision || !ReferenceEquals(State.Find(id), incoming))
        { failure = "workroom.mat.changed"; return false; }
        view = new PlacementStageView(route, whole ? PartProcessingMode.Disassemble : PartProcessingMode.Repair);
        failure = ""; return true;
    }
}
