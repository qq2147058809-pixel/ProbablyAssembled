using System;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
namespace PCExpansion;

internal static class ItemSnapshotFacts
{
    internal sealed class Entry
    {
        internal readonly (CollectionCatalog.Definition Definition, int NativeId, bool Broken)[] Collections;
        internal readonly bool Groupable;
        internal readonly int[] Identities;
        internal readonly string[] Identifiers;
        private readonly WorkroomItemCodec.Snapshot item;
        private readonly bool needsGroupSignature;
        private string? groupSignature, signatureLocale;

        internal Entry(WorkroomItemCodec.Snapshot item)
        {
            this.item = item;
            if (item.Nodes is not { Count: > 0 } nodes)
            {
                Collections = Array.Empty<(CollectionCatalog.Definition, int, bool)>();
                Identities = Array.Empty<int>();
                Identifiers = Array.Empty<string>();
                return;
            }
            Collections = ScanCollections(item).ToArray();
            Groupable = WorkroomItemCodec.HasDisplayGroupShape(item) && Collections.Length == 0 && !ContainsGallery(item);
            var root = nodes[0];
            needsGroupSignature = Groupable && (nodes.Count != 1 || root.SlotItems.Count != 0 ||
                root.Composition != null || root.Machine != null || root.Part != null ||
                root.Effects is { Count: > 0 });
            var identities = new List<int>(nodes.Count);
            var identifiers = new HashSet<string>(StringComparer.Ordinal);
            foreach (var node in WorkroomItemCodec.StoredNodes(item))
            {
                identities.Add(node.UniqueId);
                identifiers.Add(node.Identifier);
            }
            Identities = identities.ToArray();
            Identifiers = identifiers.ToArray();
        }

        // Published snapshots are immutable. Projected names change with the locale.
        internal string GroupSignature
        {
            get
            {
                if (!needsGroupSignature) return "";
                var locale = LanguageText.LocaleCode;
                if (groupSignature == null || signatureLocale != locale)
                {
                    groupSignature = BuildGroupSignature(item);
                    signatureLocale = locale;
                }
                return groupSignature;
            }
        }
    }

    private static bool ContainsGallery(WorkroomItemCodec.Snapshot item)
    {
        foreach (var node in item.Nodes)
        {
            if (GalleryCatalog.IsItem(node.Identifier) || node.SlotItems.Any(ContainsGallery) ||
                node.Composition?.Any(ContainsGallery) == true ||
                node.Machine is { } machine && (ContainsGallery(machine.Body) ||
                    machine.Parts.Any(part => ContainsGallery(part.Item))))
                return true;
        }
        return false;
    }

    private static string BuildGroupSignature(WorkroomItemCodec.Snapshot item)
    {
        var signature = new StringBuilder();
        // Length-prefixed text and counted lists keep arbitrary names and nested
        // item boundaries unambiguous without including physical identity.
        void Number(long value) => signature.Append(value.ToString(CultureInfo.InvariantCulture)).Append(':');
        void Text(string? value)
        {
            Number(value?.Length ?? -1);
            signature.Append(value);
        }
        void Flag(bool value) => signature.Append(value ? '1' : '0');
        void Items(List<WorkroomItemCodec.Snapshot>? items)
        {
            Number(items?.Count ?? -1);
            if (items != null)
                foreach (var child in items) Snapshot(child);
        }
        void Snapshot(WorkroomItemCodec.Snapshot value)
        {
            Text(value.Identifier);
            Text(value.DisplayName);
            Number(value.Value);
            Flag(value.Broken);
            Number(value.Count);
            Number(value.Nodes.Count);
            for (var i = 0; i < value.Nodes.Count; i++)
            {
                var node = value.Nodes[i];
                Text(node.Identifier);
                if (i != 0)
                {
                    node.Scalars.TryGetValue("name", out var name);
                    node.Scalars.TryGetValue("unitValue", out var unitValue);
                    node.Scalars.TryGetValue("unitCount", out var unitCount);
                    Text(name?.Value<string>());
                    Number(unitValue?.Value<long>() ?? 0);
                    Number(unitCount?.Value<int>() ?? 0);
                    Flag(Active(node.State, ComponentCatalog.BrokenTag) || Active(node.ModifiedState, ComponentCatalog.BrokenTag) ||
                        Active(node.State, "BROKEN_MACHINE") || Active(node.ModifiedState, "BROKEN_MACHINE"));
                }
                Items(node.SlotItems);
                Items(node.Composition == null ? null : node.Composition
                    .OrderBy(c => c.Identifier, StringComparer.Ordinal)
                    .ThenBy(c => c.DisplayName, StringComparer.Ordinal)
                    .ThenBy(c => c.Value)
                    .ToList());
                Flag(node.Machine != null);
                if (node.Machine is { } machine)
                {
                    Number(machine.Version);
                    Text(machine.Kind);
                    Snapshot(machine.Body);
                    Number(machine.Parts.Count);
                    foreach (var installed in machine.Parts.OrderBy(part => part.Kind, StringComparer.Ordinal).ThenBy(part => part.Index))
                    {
                        Text(installed.Kind);
                        Number(installed.Index);
                        Snapshot(installed.Item);
                    }
                }
                Flag(node.Part != null);
                if (node.Part is { } part)
                {
                    Number(part.Version);
                    Text(part.Family);
                    Text(part.Kind);
                    Number(part.Tier);
                    Number(part.CapacityGB);
                    Text(part.Specification);
                    Flag(part.Broken);
                }
                Number(node.Effects?.Count ?? 0);
                if (node.Effects is { } effects)
                    foreach (var effect in effects) Text(effect?.Identifier);
            }
        }
        Snapshot(item);
        return signature.ToString();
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
