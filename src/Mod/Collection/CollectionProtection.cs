using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
namespace PCExpansion;

/// <summary>Guard destructive commits, while leaving ordinary custody and slot moves available.</summary>
internal static class CollectionProtection
{
    // Keep only immutable conclusions for unchanged embedded envelopes. Native
    // graph edges and current reward reservations are still checked live.
    internal sealed class EmbeddedFacts
    {
        internal readonly bool Collectible;
        internal readonly IReadOnlyCollection<int> Identities;
        internal EmbeddedFacts(bool collectible, HashSet<int> identities)
        { Collectible = collectible; Identities = Array.AsReadOnly(identities.ToArray()); }
    }
    private sealed class EmbeddedEntry
    {
        internal string? Identifier, Machine, Crate, Composition;
        internal int Identity, Mask;
        internal EmbeddedFacts? Facts;
    }
    private static readonly ConditionalWeakTable<GameItem, EmbeddedEntry> embedded = new();
    private static readonly EmbeddedFacts empty = new(false, new());
    private static string? Raw(GameItem item, string tag, int bit, ref int mask)
    {
        if (!item.IsTag(tag)) return null;
        mask |= bit;
        return item.state.GetTag(tag).valueString;
    }
    internal static EmbeddedFacts ReadEmbedded(GameItem item)
    {
        var mask = 0;
        var machineRaw = Raw(item, WorkroomMachineAssembly.Tag, 1, ref mask);
        var crateRaw = Raw(item, WorkroomCrateContents.Tag, 2, ref mask);
        var compositionRaw = Raw(item, WorkroomComponentParts.CompositionTag, 4, ref mask);
        if (mask == 0) return empty;
        var entry = embedded.GetValue(item, _ => new EmbeddedEntry());
        var identifier = Core.Clean(item.identifier); var identity = item.uniqueId;
        if (entry.Facts != null && entry.Identifier == identifier && entry.Identity == identity && entry.Mask == mask &&
            string.Equals(entry.Machine, machineRaw, StringComparison.Ordinal) && string.Equals(entry.Crate, crateRaw, StringComparison.Ordinal) &&
            string.Equals(entry.Composition, compositionRaw, StringComparison.Ordinal)) return entry.Facts;

        var snapshots = new List<WorkroomItemCodec.Snapshot>();
        if (WorkroomMachineAssembly.Read(item) is { } machine)
        { snapshots.Add(machine.Body); snapshots.AddRange(machine.Parts.Select(part => part.Item)); }
        snapshots.AddRange(WorkroomCrateContents.Read(item));
        if (WorkroomComponentParts.ReadComposition(item) is { } composition) snapshots.AddRange(composition);
        var identities = new HashSet<int>(); var collectible = false;
        foreach (var snapshot in snapshots)
        {
            collectible |= ContainsSnapshot(snapshot);
            foreach (var id in WorkroomItemCodec.Identities(snapshot)) identities.Add(id);
        }
        var afterMask = 0;
        if (identifier != Core.Clean(item.identifier) || identity != item.uniqueId ||
            !string.Equals(machineRaw, Raw(item, WorkroomMachineAssembly.Tag, 1, ref afterMask), StringComparison.Ordinal) ||
            !string.Equals(crateRaw, Raw(item, WorkroomCrateContents.Tag, 2, ref afterMask), StringComparison.Ordinal) ||
            !string.Equals(compositionRaw, Raw(item, WorkroomComponentParts.CompositionTag, 4, ref afterMask), StringComparison.Ordinal) || mask != afterMask)
            throw new InvalidOperationException("收藏保护校验期间物品内部记录发生变化。");
        entry.Identifier = identifier; entry.Identity = identity; entry.Mask = mask;
        entry.Machine = machineRaw; entry.Crate = crateRaw; entry.Composition = compositionRaw;
        return entry.Facts = new EmbeddedFacts(collectible, identities);
    }
    private static bool ContainsSnapshot(WorkroomItemCodec.Snapshot? snapshot, Func<int, bool>? protectedReward = null) =>
        ContainsSnapshot(snapshot, new HashSet<WorkroomItemCodec.Snapshot>(), protectedReward);
    private static bool ContainsSnapshot(WorkroomItemCodec.Snapshot? snapshot, HashSet<WorkroomItemCodec.Snapshot> seen, Func<int, bool>? protectedReward)
    {
        if (snapshot == null) return false;
        if (!seen.Add(snapshot)) return false;
        if (CollectionCatalog.Find(snapshot.Identifier) != null) return true;
        foreach (var node in snapshot.Nodes)
        {
            if (CollectionCatalog.Find(node.Identifier) != null ||
                protectedReward != null && protectedReward(node.UniqueId)) return true;
            if (node.Machine is { } machine)
            {
                if (ContainsSnapshot(machine.Body, seen, protectedReward)) return true;
                foreach (var part in machine.Parts) if (ContainsSnapshot(part.Item, seen, protectedReward)) return true;
            }
            foreach (var part in node.SlotItems) if (ContainsSnapshot(part, seen, protectedReward)) return true;
            if (node.Composition != null)
                foreach (var part in node.Composition) if (ContainsSnapshot(part, seen, protectedReward)) return true;
        }
        return false;
    }

    internal static bool Contains(WorkroomItemCodec.Snapshot? snapshot) => Contains(snapshot, false);

    private static bool Contains(WorkroomItemCodec.Snapshot? snapshot, bool protectRewards)
    {
        try { return ContainsSnapshot(snapshot, protectRewards ? CollectionAcquisition.BoxReward : null); }
        catch (Exception ex) { return Unknown(ex); }
    }

    internal static bool Contains(GameItem? item) => Contains(item, false);

    private static bool Contains(GameItem? item, bool protectRewards, bool protectProduction = false)
    {
        if (item == null) return false;
        try
        {
            var pending = new Stack<GraphNodeStorage>();
            var seen = new HashSet<UiReference>();
            pending.Push(item);
            while (pending.Count != 0)
            {
                var node = pending.Pop();
                if (!seen.Add(node.ReferenceKey())) continue;
                if (node.As<GameItem>() is { } current)
                {
                    if (protectProduction && ProductionCycleMachine.IsMachine(current.identifier) &&
                        WorkroomDriver.Current?.Production.HasCustody(current) == true) return true;
                    if (CollectionCatalog.Find(Core.Clean(current.identifier)) != null ||
                        protectRewards && CollectionAcquisition.BoxReward(current.uniqueId)) return true;
                    var facts = ReadEmbedded(current);
                    if (facts.Collectible || protectRewards && facts.Identities.Any(CollectionAcquisition.BoxReward)) return true;
                }
                // Native inventories and mounted children are graph edges too.
                var children = node.As<GraphNodeStorage>()?.children;
                if (children != null)
                    for (var i = 0; i < children.Count; i++)
                        if (children[i] != null) pending.Push(children[i]);
            }
            return false;
        }
        catch (Exception ex) { return Unknown(ex); }
    }

    private static bool warnedUnknown;
    private static bool Unknown(Exception ex)
    {
        // Eligibility can be queried repeatedly by native UI. Log at most once.
        if (!warnedUnknown)
        {
            warnedUnknown = true;
            Core.Log?.Warning("收藏保护无法确认内部物品，已拒绝本次消耗：" + ex.Message);
        }
        return true;
    }

    [ThreadStatic] private static DestroyLease? destroyLease;

    // NPC stock cleanup calls this only after verifying that the candidate root is unplaced.
    // The exemption names one physical node, never every object in a callback.
    internal static IDisposable AllowCandidateDestroy(GameItem item) => new DestroyLease(item);
    internal static bool CandidateDestroyAllowed(GameItem item) => destroyLease?.Allows(item) == true;

    private sealed class DestroyLease : IDisposable
    {
        private readonly DestroyLease? previous;
        private readonly UiReference item, owner;
        private readonly string? run;
        private readonly int slot;
        private readonly long epoch;
        private bool disposed;

        internal DestroyLease(GameItem target)
        {
            item = target.ReferenceKey();
            var store = PlayerStore.IsInstanceExist() ? PlayerStore.Instance : null;
            owner = store?.ReferenceKey() ?? UiReference.Zero;
            run = store?.runID; slot = store?.saveSlotId ?? 0;
            epoch = (WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).State.Epoch;
            previous = destroyLease; destroyLease = this;
        }
        internal bool Allows(GameItem target)
        {
            if (disposed || item != target.ReferenceKey() || epoch != (WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).State.Epoch) return false;
            var store = PlayerStore.IsInstanceExist() ? PlayerStore.Instance : null;
            return owner == (store?.ReferenceKey() ?? UiReference.Zero) && run == store?.runID && slot == (store?.saveSlotId ?? 0);
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (ReferenceEquals(destroyLease, this)) destroyLease = previous;
        }
    }

    // Destructive operations protect reserved box rewards throughout the graph.
    // Contains alone still means a physical collectible, as required by save custody checks.
    internal static bool ProtectedNative(GameItem item) => Contains(item, true);
    internal static bool ProtectedDisposition(GameItem item) => Contains(item, true, protectProduction: true);

}
