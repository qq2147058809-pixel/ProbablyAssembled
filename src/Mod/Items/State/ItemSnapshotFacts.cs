using System;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
namespace PCExpansion;

internal static class ItemSnapshotFacts
{
    internal sealed class Entry
    {
        internal readonly (CollectionCatalog.Definition Definition, int NativeId, bool Broken)[] Collections;
        internal readonly bool Groupable;
        internal readonly int[] Identities;
        internal readonly string[] Identifiers;
        internal Entry(WorkroomItemCodec.Snapshot item)
        {
            Collections = ScanCollections(item).ToArray();
            Groupable = WorkroomItemCodec.HasDisplayGroupShape(item);
            var identities = new List<int>(item.Nodes.Count);
            var identifiers = new HashSet<string>(StringComparer.Ordinal);
            foreach (var node in WorkroomItemCodec.StoredNodes(item))
            {
                identities.Add(node.UniqueId);
                identifiers.Add(node.Identifier);
            }
            Identities = identities.ToArray();
            Identifiers = identifiers.ToArray();
        }
    }
    private sealed class Validated { }
    private static readonly ConditionalWeakTable<WorkroomItemCodec.Snapshot, Entry> entries = new();
    private static readonly ConditionalWeakTable<WorkroomItemCodec.Snapshot, Validated> validated = new();
    // Call after editing a detached builder that previously produced facts.
    // Published snapshots are replaced, never edited.
    internal static void Invalidate(WorkroomItemCodec.Snapshot item)
    { entries.Remove(item); validated.Remove(item); }
    internal static Entry Get(WorkroomItemCodec.Snapshot item) => entries.GetValue(item, value => new Entry(value));
    internal static void Validate(WorkroomItemCodec.Snapshot item)
    {
        if (validated.TryGetValue(item, out _)) return;
        if (item.Version != 2 || item.NativeTarget != NativeItemCodec.NativeTarget ||
            item.Count <= 0 || item.Orientation < 0 || item.Orientation > 3 || item.Nodes.Count == 0 ||
            item.Identifier != item.Nodes[0].Identifier || item.Footprint.Width <= 0 || item.Footprint.Height <= 0 ||
            item.Footprint.Cells.Length != checked(item.Footprint.Width * item.Footprint.Height))
            throw new InvalidOperationException("物品结构或方向无效。");
        foreach (var node in item.Nodes)
        {
            foreach (var child in node.SlotItems) Validate(child);
            if (node.Composition != null) foreach (var child in node.Composition) Validate(child);
            if (node.Machine != null)
            {
                Validate(node.Machine.Body);
                foreach (var part in node.Machine.Parts) Validate(part.Item);
            }
        }
        validated.Add(item, new Validated());
    }

    private static IEnumerable<(CollectionCatalog.Definition Definition, int NativeId, bool Broken)> ScanCollections(WorkroomItemCodec.Snapshot item)
    {
        foreach (var node in item.Nodes)
        {
            var definition = CollectionCatalog.Find(node.Identifier);
            if (definition != null)
                yield return (definition, node.UniqueId, CollectionCatalog.IsBroken(node.Identifier));
            foreach (var child in node.SlotItems.Concat(node.Composition ?? new List<WorkroomItemCodec.Snapshot>())
                         .Concat(node.Machine?.Parts.Select(part => part.Item) ?? Enumerable.Empty<WorkroomItemCodec.Snapshot>()))
                foreach (var value in ScanCollections(child)) yield return value;
        }
    }

    internal static bool SnapshotBroken(WorkroomItemCodec.Snapshot item) => item.Broken ||
        CollectionCatalog.IsBroken(item.Identifier) || item.Nodes.Any(node =>
            Active(node.State, "PCREPAIR_COLLECTION_BROKEN") || Active(node.ModifiedState, "PCREPAIR_COLLECTION_BROKEN") ||
            Active(node.State, ComponentCatalog.BrokenTag) || Active(node.ModifiedState, ComponentCatalog.BrokenTag));
    private static bool Active(Dictionary<string, Dictionary<string, JToken>> state, string tag) =>
        state.TryGetValue(tag, out var fields) && fields != null &&
        fields.TryGetValue("valueEnabled", out var enabled) && enabled.Type == JTokenType.Boolean && enabled.BoolValue();

    // Recycling grouping and admission only; general snapshot equivalence remains unchanged.
    private static bool Bare(WorkroomItemCodec.Snapshot item) => item.Count == 1 && item.Nodes.Count == 1 &&
        item.Nodes[0].Machine == null && item.Nodes[0].Composition == null && item.Nodes[0].SlotItems.Count == 0;

    internal static bool WholeRecyclingTarget(WorkroomItemCodec.Snapshot item)
    {
        var spec = ComponentCatalog.Find(item.Identifier);
        if (spec == null || !spec.Broken || !item.Broken || !Bare(item) || item.Nodes[0].Part != null ||
            !(spec.Owner.Tag == ComponentCatalog.CpuTag || spec.Tier >= 4 &&
                (spec.Owner.Tag == ComponentCatalog.MotherboardTag || spec.Owner.IsCase))) return false;
        // An empty repair/recycling target must not have an active current
        // crate, machine or component-content record.
        foreach (var tag in item.Nodes[0].State.Concat(item.Nodes[0].ModifiedState))
        {
            if (tag.Key != CaseUnboxing.LockedTagName &&
                tag.Key != WorkroomCrateContents.Tag &&
                tag.Key != WorkroomMachineAssembly.Tag &&
                tag.Key != WorkroomComponentParts.CompositionTag &&
                tag.Key != WorkroomComponentParts.PartTag) continue;
            // Disabled tags can remain in native saved state after unboxing.
            // Only a proved disabled marker is harmless; unknown state refuses.
            if (!tag.Value.TryGetValue("valueEnabled", out var enabled) || enabled.Type != JTokenType.Boolean || enabled.BoolValue()) return false;
        }
        return true;
    }

    // Permanent repair capability only: cash/material shortages and the future
    // high-tier empty-case unlock never turn a repairable item into scrap.
    internal static bool PermanentlyUnrepairable(WorkroomItemCodec.Snapshot item)
    {
        if (!SnapshotBroken(item) || !Bare(item)) return false;
        if (WorkroomComponentTemplates.TryPart(item.Identifier, out var family, out var kind, out _))
        {
            var tier = WorkroomComponentParts.ProcessingTier(item);
            return PCExpansion.Logic.Workroom.PartProcessing.Requirements(family.Key, kind, tier).Count == 0;
        }
        return WholeRecyclingTarget(item) && ComponentCatalog.Find(item.Identifier)?.Owner.IsCase == false;
    }

    internal static bool Repairable(WorkroomItemCodec.Snapshot item)
    {
        if (CollectionRepair.IsTarget(item)) return true;
        if (!Bare(item)) return false;
        if (WorkroomComponentTemplates.TryPart(item.Identifier, out var family, out var kind, out _))
            return PCExpansion.Logic.Workroom.PartProcessing.Requirements(family.Key, kind,
                    WorkroomComponentParts.ProcessingTier(item)).Count != 0;
        var spec = ComponentCatalog.Find(item.Identifier);
        return spec != null && PCExpansion.Logic.Workroom.MachineRepair.BodyRepairAllowed(
            spec.Owner.IsCase ? "case" : spec.Owner.Tag == ComponentCatalog.MotherboardTag ? "motherboard" : "",
            spec.Tier, true);
    }

    internal static bool SameRecyclingSpec(WorkroomItemCodec.Snapshot a, WorkroomItemCodec.Snapshot b)
    {
        if (a.Broken != b.Broken || !Bare(a) || !Bare(b)) return false;
        if (WholeRecyclingTarget(a)) return a.Identifier == b.Identifier && WholeRecyclingTarget(b);
        if (!WorkroomComponentTemplates.TryPart(a.Identifier, out _, out _, out _) ||
            !WorkroomComponentTemplates.TryPart(b.Identifier, out _, out _, out _) ||
            WorkroomComponentTemplates.Definition(a.Identifier).Identifier != WorkroomComponentTemplates.Definition(b.Identifier).Identifier ||
            a.Nodes[0].Part is not { } left || b.Nodes[0].Part is not { } right) return false;
        return left.Version == right.Version && left.Family == right.Family && left.Kind == right.Kind &&
            left.Tier == right.Tier && left.CapacityGB == right.CapacityGB &&
            left.Specification == right.Specification && left.Broken == right.Broken;
    }
}
