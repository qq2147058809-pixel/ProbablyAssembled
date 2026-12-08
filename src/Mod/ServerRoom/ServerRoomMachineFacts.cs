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
        var capacity = ReadCapacity(info, installedHardware: true, out var available);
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
            definition.Model.DoctorBody) { PartsAvailable = available };
    }
    private static ServerRoomMiningModel.Card Card(ServerRoomCapacity.GpuResult gpu)
    {
        var profile = CollectionHardwareProfiles.TryComponent(gpu.Identifier, out var found) ? found : null;
        return new ServerRoomMiningModel.Card
        {
            SlotIndex = gpu.Index, Tier = gpu.Tier, VramGb = checked((int)gpu.MemoryGB), Intact = gpu.Intact, Identifier = gpu.Identifier,
            OrdinaryProfile = ComponentCatalog.Find(gpu.Identifier)?.Model.Gpu,
            Special = profile == null ? null : new ServerRoomMiningModel.SpecialCard(profile.Identifier, profile.Kind,
                profile.Tier, profile.MemoryGB, profile.Watts, profile.Stable5090Multiplier, profile.Market5090Multiplier)
        };
    }
    internal static ServerRoomCapacity.Result Capacity(WorkroomMachineAssembly.MachineInfo info) =>
        ReadCapacity(info, installedHardware: false, out _);

    private static ServerRoomCapacity.Result ReadCapacity(WorkroomMachineAssembly.MachineInfo info, bool installedHardware, out bool available)
    {
        ServerRoomMachine.ValidateInfo(info, info.Body.Identifier, info.Body.Nodes[0].UniqueId);
        available = ServerRoomMachine.PartsAvailable(info);
        var assessment = ServerRoomMachine.AssessParts(info, installedHardware || available);
        if (!ServerRoomMachine.TryDefinition(info.Body.Identifier, out var definition))
            throw new InvalidOperationException("专用机器定义缺失。");
        var parts = info.Parts.Select(part =>
        {
            var item = part.Item;
            var intact = ServerRoomMachine.IntactComponent(item);
            if (item.Identifier == ServerRoomMiningModel.ArrayCoprocessor)
                return new ServerRoomCapacity.Part(part.Kind, part.Index, 1, 0, intact, item.Identifier);
            if (CollectionHardwareProfiles.TryComponent(item.Identifier, out var special))
                return new ServerRoomCapacity.Part(part.Kind, part.Index, special.Tier, special.MemoryGB, intact,
                    special.Identifier, special.BaseCompute, special.RequiredMemoryGB, special.Watts);
            if (part.Kind == "gpu")
            {
                var gpu = MachineBenchmark.ReadOrdinaryGpu(item, ComponentCatalog.Find(item.Identifier)!);
                var profile = gpu.ModelItem.Model.Gpu!;
                return new ServerRoomCapacity.Part(part.Kind, part.Index, gpu.ModelItem.Tier, gpu.MemoryGB, intact,
                    gpu.ModelItem.Model.Identifier(!intact), profile.CoreHash, profile.StandardMemoryGB);
            }
            var tier = part.Kind == "cpu" ? ComponentCatalog.FindSaved(item.Identifier)!.Value.Tier :
                WorkroomComponentAssembly.Configuration(item);
            return new ServerRoomCapacity.Part(part.Kind, part.Index, tier,
                WorkroomComponentAssembly.Capacity(item), intact, item.Identifier);
        });
        return ServerRoomCapacity.Evaluate(new ServerRoomCapacity.Input(info.Kind, definition.Tier,
            ServerRoomMachine.IntactComponent(info.Body), definition.Model.DoctorBody,
            assessment.CanRun, assessment.Intact, assessment.MissingParts, parts));
    }
}
