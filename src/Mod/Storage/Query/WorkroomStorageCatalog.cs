using System;
using System.Collections.Generic;

namespace PCExpansion;

/// <summary>只读目录投影；分组不改变保管记录、单件数量或取出事务。</summary>
internal static class WorkroomStorageCatalog
{
    // Revision is the identity of fully validated immutable facts. Unknown entries
    // forbid merging and reuse of a filtered result; records remain owned by storage.
    internal sealed class Group
    {
        private readonly List<WorkroomStorageState.Record> records = new();
        private readonly List<object?> snapshots = new();
        private (string? Query, string? Category, string? State, string? Type, string? Assembly) filter;
        private bool filtered;
        private Group? filteredResult;
        internal Group(WorkroomStorageState.Record record) => records.Add(record);
        internal WorkroomStorageState.Record Representative => records[0];
        internal int Count => records.Count;
        internal bool CanTake => Representative.Place == "box" && Representative.Item.Count == 1;
        internal void Add(WorkroomStorageState.Record record) { records.Add(record); filtered = false; }

        internal void SetMembers(List<WorkroomStorageState.Record> next, List<object?> entries)
        {
            var same = records.Count == next.Count && snapshots.Count == entries.Count;
            for (var i = 0; same && i < next.Count; i++)
                same = entries[i] != null && ReferenceEquals(records[i], next[i]) && ReferenceEquals(snapshots[i], entries[i]);
            if (same) return;
            records.Clear(); records.AddRange(next);
            snapshots.Clear(); snapshots.AddRange(entries);
            filtered = false;
        }

        internal Group? Filter(string? query, string? category, string? state, string? type, string? assembly)
        {
            var key = (query, category, state, type, assembly);
            if (filtered && filter == key) return filteredResult;
            Group? result = null;
            foreach (var record in records)
            {
                if (!Matches(record, query, category, state, type, assembly)) continue;
                if (result == null) result = new Group(record);
                else result.Add(record);
            }
            filter = key; filtered = true; filteredResult = result;
            return result;
        }
    }

    private static bool Matches(WorkroomStorageState.Record record, string? query, string? category, string? state, string? type, string? assembly)
    {
        var item = record.Item;
        if (!string.IsNullOrEmpty(category) && category != "all" && category != CategoryFor(item.Identifier)) return false;
        if (state == "intact" && item.Broken || state == "broken" && !item.Broken) return false;
        if (!string.IsNullOrEmpty(type) && type != "all" && type != TypeFor(item)) return false;
        if (assembly == "assembled" && !IsAssembled(item) || assembly == "unassembled" && IsAssembled(item)) return false;
        var text = (query ?? "").Trim();
        return text.Length == 0 || WorkroomQueryPresentation.MatchesText(text, item.DisplayName, item.Identifier);
    }

    // Describe the current root assembly, not its origin or the contents of a crate.
    // Empty machine envelopes remain after removing the last dedicated-machine part.
    internal static bool IsAssembled(WorkroomItemCodec.Snapshot item) =>
        item.Nodes is { Count: > 0 } && item.Nodes[0] is { } root &&
        (root.Composition is { Count: > 0 } || root.Machine?.Parts is { Count: > 0 });

    // Reuse unaffected groups and their filtered members across publications.
    // Only managed record references are walked; unchanged payloads are not parsed again.
    internal sealed class Index
    {
        private Dictionary<(string Name, long Value, bool Broken, string Single), Group> previous = new();

        internal IReadOnlyList<Group> Update(IEnumerable<WorkroomStorageState.Record> records)
        {
            var result = new List<Group>();
            var next = new Dictionary<(string Name, long Value, bool Broken, string Single), Group>();
            var members = new Dictionary<Group, (List<WorkroomStorageState.Record> Records, List<object?> Entries)>();
            foreach (var record in records)
            {
                if (record.Place != "box" && record.Place != "cleanup" && record.Place != "delivery") continue;
                var item = record.Item;
                object? revision = null;
                var groupable = false;
                try
                {
                    var facts = ItemSnapshotFacts.Get(item);
                    revision = facts;
                    groupable = facts.Groupable;
                }
                catch (Exception ex) when (ex is Newtonsoft.Json.JsonException or InvalidOperationException or ArgumentException or
                    FormatException or OverflowException or KeyNotFoundException or NotSupportedException) { }
                var key = WorkroomQueryPresentation.GroupKey(item.DisplayName ?? "", item.Value, item.Broken,
                    record.Place, record.Id, revision != null, groupable);
                if (!next.TryGetValue(key, out var group))
                {
                    if (!previous.TryGetValue(key, out group)) group = new Group(record);
                    next.Add(key, group); result.Add(group);
                    members.Add(group, (new(), new()));
                }
                members[group].Records.Add(record); members[group].Entries.Add(revision);
            }
            foreach (var pair in members) pair.Key.SetMembers(pair.Value.Records, pair.Value.Entries);
            previous = next;
            return result;
        }
    }

    // Keep first-occurrence catalog order; do not change custody order or counts.
    internal static int Query(IReadOnlyList<Group> catalog, List<Group> result,
        string? query, string? category, string? state, string? type, string? assembly)
    {
        result.Clear();
        var count = 0;
        for (var i = 0; i < catalog.Count; i++)
            if (catalog[i].Filter(query, category, state, type, assembly) is { } match)
            { result.Add(match); count += match.Count; }
        return count;
    }

    internal static string TypeFor(WorkroomItemCodec.Snapshot item)
    {
        // Unique collections remain non-groupable. Classification alone must
        // not grant stack/group or installation capabilities.
        if (WorkroomItemCodec.IsUnassembledSingle(item) && HardwareProfile(item.Identifier) != null) return "component";
        if (!WorkroomItemCodec.HasDisplayGroupShape(item)) return "other";
        if (WorkroomComponentTemplates.TryPart(item.Identifier, out _, out _, out _)) return "dismantled";
        if (WorkroomItemCodec.IsRepairMaterial(item.Identifier)) return "other";
        return CategoryFor(item.Identifier) is "cpu" or "motherboard" or "gpu" or "ram" or "ssd" or
            "psu" or "fan" or "cooler" or "case" ? "component" : "other";
    }

    private static CollectionHardwareProfiles.Profile? HardwareProfile(string identifier)
    {
        var intact = CollectionCatalog.Find(identifier)?.IntactId ?? identifier;
        return CollectionHardwareProfiles.TryComponent(intact, out var profile) ? profile : null;
    }

    internal static string CategoryFor(string identifier)
    {
        if (HardwareProfile(identifier) is { } hardware) return hardware.Kind;
        if (WorkroomItemCodec.IsRepairMaterial(identifier)) return "material";
        if (WorkroomComponentTemplates.TryPart(identifier, out var family, out _, out _)) return family.Key;
        if (ComponentCatalog.IsDedicatedMachine(identifier)) return "case";
        return ComponentCatalog.Find(identifier)?.Owner.Stem switch
        {
            "component_cpu" => "cpu", "component_motherboard" => "motherboard", "component_gpu" => "gpu",
            "component_ram" => "ram", "component_hdd" => "ssd", "component_psu" => "psu",
            "component_fan" => "fan", "component_cooler" => "cooler", "computer_case" => "case", _ => "other"
        };
    }
}
