using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using PCExpansion.Logic.Benchmark;

namespace PCExpansion;

/// <summary>只复用相同保存内容的验证结果；不保留原生物品、可变机器记录或快照。</summary>
internal static class WorkroomMachineFacts
{
    internal sealed class Facts
    {
        internal Facts(WorkroomMachineAssembly.MachineInfo machine, WorkroomMachineAssembly.Assessment assessment)
        {
            Value = WorkroomMachineAssembly.Value(machine);
            SaleValue = WorkroomMachineAssembly.SaleValue(machine);
            SaleParts = Array.AsReadOnly(WorkroomMachineAssembly.FlattenSale(machine).ToArray());
            BodyValue = machine.Body.Value;
            BodyBroken = machine.Body.Broken;
            Complete = assessment.Complete;
            PartCount = machine.Parts.Count;
            // Copy the immutable flattened values; never retain the mutable assessment list.
            Parts = Array.AsReadOnly(assessment.Parts.Select(p =>
                new CaseEconomy.PartRecord(p.TypeTag, p.Tier, p.Broken, p.Value)).ToArray());
            ConfigurationTier = WorkroomMachineAssembly.ConfigurationTier(machine);
            StoredIdentities = Array.AsReadOnly(machine.Parts.SelectMany(p => WorkroomItemCodec.Identities(p.Item)).ToArray());
            Benchmark = MachineBenchmarkRecord.Read(machine, assessment);
        }

        internal long Value { get; }
        internal long SaleValue { get; }
        internal IReadOnlyList<CaseEconomy.PartRecord> SaleParts { get; }
        internal long BodyValue { get; }
        internal bool BodyBroken { get; }
        internal bool Complete { get; }
        internal int PartCount { get; }
        internal int ConfigurationTier { get; }
        internal IReadOnlyList<CaseEconomy.PartRecord> Parts { get; }
        internal IReadOnlyList<int> StoredIdentities { get; }
        internal BenchmarkReport Benchmark { get; }
    }

    private sealed record Entry(string Identifier, int Identity, int Length, string? Raw, byte[]? Digest, Facts Facts)
    {
        // Only LRU metadata changes on a hit; verified identity and facts keep
        // their immutable record fields without allocating a replacement Entry.
        internal long Used;
    }
    private const int MaxEntries = 32, MaxCharacters = 4 * 1024 * 1024;
    private static readonly Dictionary<UiReference, Entry> Entries = new();
    private static long epoch = -1, sequence;
    // Session identity invalidates facts without retaining the retired driver/document.
    private static WeakReference<WorkroomStorageState>? state;
    private static int characters;

    // Called on the game thread. Pointer selects a candidate only; it never establishes identity.
    internal static Facts? Read(GameItem item)
    {
#if FORMAL_DIAGNOSTICS
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        var hit = false;
#endif
        var length = 0;
#if FORMAL_DIAGNOSTICS
        try
        {
#endif
            var currentState = (WorkroomDriver.Current?.Storage ?? throw new InvalidOperationException("库存拥有者尚未接入。")).State;
            var currentEpoch = currentState.Epoch;
            if (epoch != currentEpoch || state == null || !state.TryGetTarget(out var cachedState) || !ReferenceEquals(cachedState, currentState))
            {
                Entries.Clear(); characters = 0; state = new WeakReference<WorkroomStorageState>(currentState); epoch = currentEpoch;
            }
            var pointer = item.ReferenceKey();
            if (!item.IsTag(WorkroomMachineAssembly.Tag)) { Remove(pointer); return null; }
            var identifier = Core.Clean(item.identifier);
            var identity = item.uniqueId;
            var raw = item.state.GetTag(WorkroomMachineAssembly.Tag).valueString;
            length = raw?.Length ?? 0;
            // Oversized records still cache immutable facts; retain a digest instead
            // of making their size a reason to parse the entire tree every frame.
            var digest = length > MaxCharacters ? LargeRecordDigest(raw!) : null;
            if (Entries.TryGetValue(pointer, out var entry) && entry.Identifier == identifier &&
                entry.Identity == identity && entry.Length == length && (digest == null ?
                    string.Equals(entry.Raw, raw, StringComparison.Ordinal) :
                    entry.Digest != null && Enumerable.SequenceEqual(digest, entry.Digest)))
            {
                entry.Used = ++sequence;
#if FORMAL_DIAGNOSTICS
                hit = true;
#endif
                return entry.Facts;
            }
            // Invalid or changed content must never fall back to an earlier successful result.
            Remove(pointer);
            var machine = WorkroomMachineAssembly.ReadAssessed(item, out var assessment)
                ?? throw new InvalidOperationException("机器记录在读取期间变化。");
            var facts = new Facts(machine, assessment!);
            if (!ReferenceEquals(currentState, WorkroomDriver.Current?.Storage.State) || epoch != currentState.Epoch || identifier != Core.Clean(item.identifier) || identity != item.uniqueId ||
                !item.IsTag(WorkroomMachineAssembly.Tag) ||
                !string.Equals(raw, item.state.GetTag(WorkroomMachineAssembly.Tag).valueString, StringComparison.Ordinal))
                throw new InvalidOperationException("机器记录在验证期间变化。");
            MachineBenchmarkRecord.PersistNative(item, machine);
            raw = item.state.GetTag(WorkroomMachineAssembly.Tag).valueString;
            length = raw?.Length ?? 0;
            digest = length > MaxCharacters ? LargeRecordDigest(raw!) : null;
            if (raw != null)
            {
                var retained = digest == null ? length : 0;
                while (Entries.Count >= MaxEntries || characters + retained > MaxCharacters)
                    Remove(Entries.OrderBy(pair => pair.Value.Used).First().Key);
                Entries.Add(pointer, new Entry(identifier, identity, length, digest == null ? raw : null, digest, facts) { Used = ++sequence });
                characters += retained;
            }
            return facts;
#if FORMAL_DIAGNOSTICS
        }
        finally { FeedbackDiagnostics.MachineFactsRead(start, hit, length); }
#endif
    }

    private static byte[] LargeRecordDigest(string raw) => FormalOperationsHash.Bytes(MemoryMarshal.AsBytes(raw.AsSpan()));

    private static void Remove(UiReference pointer)
    {
        if (!Entries.TryGetValue(pointer, out var entry)) return;
        characters -= entry.Raw?.Length ?? 0;
        Entries.Remove(pointer);
    }
}
