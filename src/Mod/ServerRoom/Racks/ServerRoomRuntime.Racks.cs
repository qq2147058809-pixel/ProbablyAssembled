using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

internal sealed partial class ServerRoomRuntime
{
    internal IReadOnlyList<WorkroomStorageState.Record> AvailableBodies() => RackSources()
        .Where(record => ServerRoomMachine.TryDefinition(record.Item.Identifier, out _)).ToArray();
    internal IReadOnlyList<WorkroomStorageState.Record> AvailableParts(string kind) => RackSources()
        .Where(record => ServerRoomRackRules.PartKind(ServerRoomMachine.PartFacts(record.Item, false)) == kind).ToArray();
    private IEnumerable<WorkroomStorageState.Record> RackSources() =>
        OwnerCurrent() && adapter.Storage.Ready
            ? adapter.Storage.Items.Where(record => ServerRoomRackRules.Available(record.Place))
            : Enumerable.Empty<WorkroomStorageState.Record>();

    private bool RackAllowed(ServerRoomRackRules.Refusal reason)
    {
        if (reason == ServerRoomRackRules.Refusal.None) return true;
        LastFailure = new InvalidOperationException(ServerRoomRackNative.Refusal(reason)); return false;
    }
    private bool HardwareAvailable(WorkroomStorageState.Record body)
    {
        if (ServerRoomMachine.PartsAvailable(body.Item.Nodes[0].Machine)) return true;
        LastFailure = new InvalidOperationException(LanguageText.Get("workroom.component.unavailable"));
        return false;
    }
    private WorkroomStorageState.Record? MovableRack(ServerRoomState.Document current, int rack)
    {
        var reference = current.Racks.SingleOrDefault(entry => entry.RackIndex == rack);
        if (!RackAllowed(ServerRoomRackRules.Move(reference != null, reference?.PoweredOn == true,
                reference != null && current.Leases.Any(lease => lease.RecordId == reference.RecordId)))) return null;
        var body = adapter.Storage.FindRack(rack);
        if (body == null || body.Id != reference!.RecordId || body.Item.Nodes[0].UniqueId != reference.UniqueId)
            throw new InvalidOperationException("机位与物品保管记录不一致，已停止操作。");
        return body;
    }
    internal bool RackBody(int rack, string recordId) => Run(current =>
    {
        var source = adapter.Storage.Find(recordId);
        if (source != null && !HardwareAvailable(source)) return null;
        var definition = source != null && ServerRoomMachine.TryDefinition(source.Item.Identifier, out var found) ? found : null;
        var reason = ServerRoomRackRules.Rack(rack, ServerRoomState.UnlockedSlots(current),
            current.Racks.Any(entry => entry.RackIndex == rack) || adapter.Storage.FindRack(rack) != null,
            ServerRoomState.HighestTier(current), source?.Place ?? "", source?.Item.Count ?? 0,
            definition?.Model, source != null && !ItemSnapshotFacts.SnapshotBroken(source.Item));
        if (!RackAllowed(reason)) return null;
        var next = ServerRoomState.Advance(current);
        next.Racks.Add(new ServerRoomState.RackReference
        {
            RackIndex = rack, RecordId = recordId, UniqueId = source!.Item.Nodes[0].UniqueId,
            Kind = definition!.Kind, CoinId = ServerRoomState.CoinIds[0], Priority = rack
        });
        if (definition.Kind == ServerRoomMachine.Mining)
        {
            var identity = source.Item.Nodes[0].UniqueId;
            var health = next.Maintenance.SingleOrDefault(item => item.UniqueId == identity);
            if (health == null) next.Maintenance.Add(new ServerRoomState.Maintenance { UniqueId = identity, Tier = definition.Tier });
            else if (health.Tier != definition.Tier) throw new InvalidOperationException("箱体身份与维护型号不一致。");
        }
        ServerRoomState.Validate(next);
        var records = adapter.Storage.Items.Select(record => record.Id == recordId
            ? WorkroomStorageState.Copy(record, "rack", WorkroomStorageState.RackSlot(rack)) : record).ToList();
        return new PreparedChange(new ServerRoomState.Change(next, 0), records);
    }, true);
    internal bool TakeBody(int rack) => Run(current =>
    {
        var source = MovableRack(current, rack);
        if (source == null) return null;
        var next = ServerRoomState.Advance(current); next.Racks.RemoveAll(entry => entry.RackIndex == rack);
        ServerRoomState.Validate(next);
        var records = adapter.Storage.Items.Select(record => record.Id == source.Id
            ? WorkroomStorageState.Copy(record, "box", "") : record).ToList();
        return new PreparedChange(new ServerRoomState.Change(next, 0), records);
    }, true);
    internal bool Install(int rack, string sourceId) => Run(current =>
    {
        var body = MovableRack(current, rack);
        if (body == null || !HardwareAvailable(body)) return null;
        var source = adapter.Storage.Find(sourceId);
        if (source == null) { RackAllowed(ServerRoomRackRules.Refusal.PartSource); return null; }
        if (!ServerRoomMachine.TryDefinition(body.Item.Identifier, out var definition))
            throw new InvalidOperationException("机架本体型号无效。");
        var facts = ServerRoomMachine.PartFacts(source.Item);
        if (!RackAllowed(ServerRoomRackRules.Install(source.Place, facts, definition.Kind))) return null;
        var info = ServerRoomRackNative.Draft(body.Item, definition);
        var kind = facts.Kind;
        var index = ServerRoomRackRules.FirstSlot(definition.Model, kind,
            info.Parts.Select(part => new ServerRoomRackRules.Slot(part.Kind, part.Index)));
        if (index < 0) { RackAllowed(ServerRoomRackRules.Refusal.SlotsFull); return null; }
        info.Parts.Add(new WorkroomMachineAssembly.Installed { Kind = kind, Index = index, Item = source.Item });
        var assembled = MachineSnapshot.Assemble(body.Item, info, NativePreparation);
        if (assembled == null) return null;
        var records = adapter.Storage.Items.Where(record => record.Id != sourceId).Select(record => record.Id == body.Id
            ? WorkroomStorageState.Copy(record, "rack", record.Slot, assembled) : record).ToList();
        return new PreparedChange(new ServerRoomState.Change(ServerRoomState.Advance(current), 0), records);
    }, true);
    internal bool Remove(int rack, string kind, int index) => Run(current =>
    {
        var body = MovableRack(current, rack);
        if (body == null || !HardwareAvailable(body)) return null;
        if (!ServerRoomMachine.TryDefinition(body.Item.Identifier, out var definition))
            throw new InvalidOperationException("机架本体型号无效。");
        var info = ServerRoomRackNative.Draft(body.Item, definition);
        var selected = info.Parts.SingleOrDefault(part => part.Kind == kind && part.Index == index);
        if (selected == null) { RackAllowed(ServerRoomRackRules.Refusal.PartMissing); return null; }
        info.Parts.Remove(selected);
        var assembled = MachineSnapshot.Assemble(body.Item, info, NativePreparation);
        if (assembled == null) return null;
        var records = adapter.Storage.Items.Select(record => record.Id == body.Id
            ? WorkroomStorageState.Copy(record, "rack", record.Slot, assembled) : record).ToList();
        // V3 installed parts save their physical snapshots, not source record
        // headers. A newly detached part has no historical ReturnTo to invent.
        records.Add(new WorkroomStorageState.Record { Id = Guid.NewGuid().ToString("N"), Place = "box", Item = selected.Item });
        return new PreparedChange(new ServerRoomState.Change(ServerRoomState.Advance(current), 0), records);
    }, true);
}
