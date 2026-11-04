using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;

namespace PCExpansion;

// Native snapshots are mapped once per operation. A lease's persisted
// Configuration keeps exactly the old WorkroomJson + length + SHA256 encoding.
internal static class ServerRoomMachineFacts
{
    private sealed class ConfigurationImage
    {
        internal readonly ItemSnapshotFacts.Entry Facts;
        internal readonly string Fingerprint;
        internal ConfigurationImage(ItemSnapshotFacts.Entry facts, string fingerprint)
        { Facts = facts; Fingerprint = fingerprint; }
    }
    private static readonly ConditionalWeakTable<WorkroomItemCodec.Snapshot, ConfigurationImage> configurations = new();
    internal static IReadOnlyList<ServerRoomEconomy.MachineFact> Read(WorkroomStorageState state, ServerRoomState.Document current) =>
        current.Racks.Select(reference => Read(state, reference)).ToArray();
    internal static ServerRoomEconomy.MachineFact Read(WorkroomStorageState state, ServerRoomState.Document current, string recordId) =>
        Read(state, current.Racks.Single(reference => reference.RecordId == recordId));
    private static ServerRoomEconomy.MachineFact Read(WorkroomStorageState state, ServerRoomState.RackReference reference)
    {
        var record = state.FindRack(reference.RackIndex);
        if (record == null || record.Id != reference.RecordId || record.Item.Nodes.Count == 0 ||
            record.Item.Nodes[0].UniqueId != reference.UniqueId ||
            !ServerRoomMachine.TryDefinition(record.Item.Identifier, out var definition) || definition.Kind != reference.Kind)
            throw new InvalidOperationException("机位物品身份已变化，停止经营操作。");
        var info = record.Item.Nodes[0].Machine ?? new WorkroomMachineAssembly.MachineInfo
            { Version = 3, Kind = definition.Kind, Body = record.Item };
        var capacity = Capacity(info);
        var facts = ItemSnapshotFacts.Get(record.Item);
        if (!configurations.TryGetValue(record.Item, out var configuration) || !ReferenceEquals(configuration.Facts, facts))
        {
            var raw = WorkroomJson.Serialize(info);
            using var hash = System.Security.Cryptography.SHA256.Create();
            configuration = new ConfigurationImage(facts, "present:" + raw.Length + ":" +
                BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(raw))).Replace("-", ""));
            configurations.Remove(record.Item); configurations.Add(record.Item, configuration);
        }
        return new ServerRoomEconomy.MachineFact(reference.RecordId, reference.UniqueId, reference.Kind,
            capacity.Tier, capacity.EffectiveCompute, capacity.Watts, capacity.CanRun,
            capacity.Gpus.Select(gpu => Card(gpu)).ToArray(), configuration.Fingerprint,
            CollectionHardwareProfiles.IsDoctorBody(info.Body.Identifier));
    }
    private static ServerRoomMiningModel.Card Card(ServerRoomCapacity.GpuResult gpu)
    {
        var profile = CollectionHardwareProfiles.TryComponent(gpu.Identifier, out var found) ? found : null;
        return new ServerRoomMiningModel.Card
        {
            Tier = gpu.Tier, VramGb = checked((int)gpu.MemoryGB), Intact = gpu.Intact, Identifier = gpu.Identifier,
            Special = profile == null ? null : new ServerRoomMiningModel.SpecialCard(profile.Identifier, profile.Kind,
                profile.Tier, profile.MemoryGB, profile.Watts, profile.Stable5090Multiplier, profile.Market5090Multiplier)
        };
    }
    private static int Tier(WorkroomItemCodec.Snapshot item) =>
        CollectionHardwareProfiles.TryComponent(item.Identifier, out var profile) ? profile.Tier :
        item.Nodes[0].Composition is { } parts ? WorkroomComponentParts.EffectiveTier(parts) : ComponentCatalog.Find(item.Identifier)!.Tier;
    private static long Memory(WorkroomItemCodec.Snapshot item)
    {
        if (CollectionHardwareProfiles.TryComponent(item.Identifier, out var profile)) return profile.MemoryGB;
        if (item.Nodes[0].Composition is { } parts)
            return parts.Aggregate(0L, (sum, part) => checked(sum + (part.Nodes[0].Part?.CapacityGB ?? 0)));
        if (!WorkroomComponentTemplates.TryWhole(item.Identifier, out var family, out var tier, out _)) return 0;
        return family.Kinds.Aggregate(0L, (sum, kind) => checked(sum +
            (long)family.DefaultCount(kind, tier) * WorkroomComponentTemplates.DefaultPart(family, kind, tier).CapacityGB));
    }
    internal static ServerRoomCapacity.Result Capacity(WorkroomMachineAssembly.MachineInfo info)
    {
        var assessment = ServerRoomMachine.Assess(info);
        if (!ServerRoomMachine.TryDefinition(info.Body.Identifier, out var definition))
            throw new InvalidOperationException("专用机器定义缺失。");
        var parts = info.Parts.Select(part =>
        {
            var profile = CollectionHardwareProfiles.TryComponent(part.Item.Identifier, out var found) ? found : null;
            return new ServerRoomCapacity.Part(part.Kind, part.Index, Tier(part.Item), Memory(part.Item),
                ServerRoomMachine.IntactComponent(part.Item), part.Item.Identifier,
                profile?.BaseCompute, profile?.RequiredMemoryGB, profile?.Watts);
        });
        return ServerRoomCapacity.Evaluate(new ServerRoomCapacity.Input(info.Kind, definition.Tier,
            ServerRoomMachine.IntactComponent(info.Body), CollectionHardwareProfiles.IsDoctorBody(info.Body.Identifier),
            assessment.CanRun, assessment.Intact, assessment.MissingParts, parts));
    }
}
