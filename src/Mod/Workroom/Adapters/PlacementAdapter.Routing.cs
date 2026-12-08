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
    private (WorkroomStorageState.Record Source, long Epoch, long Revision) bodyPreviewKey;
    // Null means the managed plan failed. A valid plan keeps only the outstanding shop returns.
    private WorkroomStorageState.Record[]? bodyShopReturns;

    internal void ResetBodyPreview()
    {
        bodyPreviewKey = default;
        bodyShopReturns = null;
    }

    internal bool CanRouteBody(WorkroomStorageState.Record source)
    {
        var epoch = State.Epoch;
        if (!WorkroomComponentAssembly.Ready(epoch) || !Available(epoch)) return false;
        var key = (source, epoch, State.Revision);
        if (key != bodyPreviewKey)
        {
            var shopReturns = PlanBodyReturns(source);
            if (State.Epoch != epoch || State.Revision != key.Revision) return false;
            bodyPreviewKey = key;
            bodyShopReturns = shopReturns;
        }
        if (bodyShopReturns == null) return false;
        foreach (var record in bodyShopReturns)
        {
            if (!ReferenceEquals(State.FindSlot(record.Slot), record)) return false;
            var target = NativeInventoryAccess.Inventory(record.ReturnTo!.Inventory);
            if (target == null || target.IsInsertLocked() || target.IsRemoveLocked() || !GeneralHelper.MayPlayerInsertInto(target)) return false;
        }
        return Available(epoch) && State.Revision == key.Revision;
    }

    private WorkroomStorageState.Record[]? PlanBodyReturns(WorkroomStorageState.Record source)
    {
        var item = source.Item;
        if (source.Place != "room" || !ReferenceEquals(State.Find(source.Id), source) || !WorkroomItemCodec.CanUseOne(item) ||
            !WorkroomComponentTemplates.TryPart(item.Identifier, out var family, out var kind, out _) || kind != "body" ||
            item.Nodes.Count != 1 || item.Nodes[0].SlotItems.Count != 0 || item.Nodes[0].Composition != null || item.Nodes[0].Machine != null ||
            State.FindSlot(WorkroomComponentAssembly.Slot(family, "body")) != null) return null;
        var slots = StagingRules.ComponentModeSlots();
        var returning = slots.Select(State.FindSlot).OfType<WorkroomStorageState.Record>().ToArray();
        var managed = returning.Where(record => record.ReturnTo?.Place != "shop").ToArray();
        // Build resolves equal footprints in document order when several room returns compete for space.
        if (managed.Length > 1)
            managed = State.Items.Where(record => record.Place == "slot" && slots.Contains(record.Slot) && record.ReturnTo?.Place != "shop").ToArray();
        if (managed.Length != 0 && !ReturnPlanner.CanReturn(managed, source.Id)) return null;
        return returning.Where(record => record.ReturnTo?.Place == "shop").ToArray();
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
        failure = result ? "" : "workroom.mat." + (reason == "return_full" ? "full" : reason == "changed" ? "changed" : reason == "platform_mismatch" ? "platform_mismatch" : "unavailable");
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
        if (facts.Count == 1 && !whole && machineFamily.Length == 0 && !facts.Broken && (!leaf || kind != "body"))
        {
            if (facts.Cpu && surface == PlacementSurface.Motherboard)
            {
                var refusal = WorkroomMachineAssembly.CpuSlotRefusal(item, State.FindSlot);
                if (refusal.Length != 0 || ComponentCatalog.AmdEnabled && !FitsStagedTiers(WorkroomMachineAssembly.CpuSlot, item, State.FindSlot))
                {
                    failure = refusal == "platform_mismatch" ? "workroom.mat.platform_mismatch" : "workroom.mat.no_slot";
                    return false;
                }
                open.Add(new StagingRoute(PlacementDestination.Motherboard, MachineLayout.Motherboard, WorkroomMachineAssembly.CpuSlot));
            }
            else if (!facts.Cpu && surface == PlacementSurface.Components)
            {
                foreach (var template in WorkroomComponentTemplates.All)
                    foreach (var slot in WorkroomComponentAssembly.Slots(template))
                        if (slot != WorkroomComponentAssembly.Slot(template, "body") && WorkroomComponentAssembly.Accepts(slot, item))
                            open.Add(new StagingRoute(PlacementDestination.ComponentAssembly, template.Key, slot));
            }
            else if (!facts.Cpu)
            {
                var motherboard = surface == PlacementSurface.Motherboard;
                var machine = motherboard ? MachineLayout.Motherboard : MachineLayout.Case;
                foreach (var slot in MachineLayout.Slots(machine))
                    if (slot != MachineLayout.MainSlot(machine) && slot != WorkroomMachineAssembly.CpuSlot &&
                        WorkroomMachineAssembly.Accepts(slot, item, State.FindSlot))
                        open.Add(new StagingRoute(motherboard ? PlacementDestination.Motherboard : PlacementDestination.Case, machine, slot));
            }
        }
        var route = StagingRules.Route(facts, surface, open);
        if (!route.Allowed) { failure = "workroom.mat." + route.Refusal; return false; }
        var returning = route.Destination == PlacementDestination.Processing || route.Destination == PlacementDestination.ComponentAssembly && leaf && kind == "body" ?
            StagingRules.ComponentModeSlots() : route.Destination == PlacementDestination.Motherboard || route.Destination == PlacementDestination.Case ?
            Expanded(new[] { route.Slot }) : new HashSet<string>(StringComparer.Ordinal);
        if (route.Destination == PlacementDestination.ComponentAssembly || route.Destination == PlacementDestination.Processing) returning.Add(WorkroomComponentAssembly.Disassembly);
        selected = State.Items.Where(record => record.Place == "slot" && returning.Contains(record.Slot)).ToArray();
        // Open-slot routes were checked against this same revision. Fixed routes
        // must instead be checked with the records they will replace removed.
        if (!open.Contains(route) && !WorkroomComponentAssembly.Accepts(route.Slot, item,
            value => returning.Contains(value) ? null : State.FindSlot(value)))
        { failure = "workroom.mat.no_slot"; return false; }
        if (validatePose) WorkroomItemCodec.Reorient(item, orientation);
        if (!ReturnPlanner.CanReturn(selected, incoming.Id)) { failure = "workroom.mat.full"; return false; }
        if (!Available(expected) || State.Revision != revision || !ReferenceEquals(State.Find(id), incoming))
        { failure = "workroom.mat.changed"; return false; }
        view = new PlacementStageView(route, whole ? PartProcessingMode.Disassemble : PartProcessingMode.Repair);
        failure = ""; return true;
    }
}
