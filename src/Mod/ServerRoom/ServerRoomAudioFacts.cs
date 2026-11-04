using System;
using System.Linq;

namespace PCExpansion;

// Audio borrows the environment's original driver. It can observe/forecast,
// but cannot settle income or silently attach itself to a replacement session.
internal sealed class ServerRoomAudioFacts : IRoomAudioFacts
{
    private readonly WorkroomDriver owner;
    internal ServerRoomAudioFacts(WorkroomDriver owner) => this.owner = owner;

    public RoomAudioObservation Observe()
    {
        var doc = owner.ServerRoom.Current;
        var store = NativeGameAccess.ExistingStore;
        return new RoomAudioObservation(doc?.Revision ?? -1, owner.Storage.State.Revision,
            store?.GetCash() ?? 0,
            ReferenceEquals(WorkroomDriver.Current, owner) && store != null &&
            owner.ServerRoom.Ready && owner.CollectionEffects.Current.Ready,
            doc?.Network.Day != null);
    }

    public RoomAudioForecast Evaluate(RoomAudioObservation observation)
    {
        var now = Observe();
        if (!observation.Ready || !now.Ready ||
            now.MachineRevision != observation.MachineRevision ||
            now.StorageRevision != observation.StorageRevision ||
            now.Cash != observation.Cash || now.HasNetworkDay != observation.HasNetworkDay)
            throw new InvalidOperationException("机房音频预测来源已变化。");
        var doc = owner.ServerRoom.Current ?? throw new InvalidOperationException("机房预测缺少真实状态。");
        if (!now.HasNetworkDay) return new RoomAudioForecast(0, false);
        var facts = owner.ServerRoom.MachineFacts(doc);
        var plan = now.Cash >= 0 ? ServerRoomEconomy.Plan(doc, facts, now.Cash, benefits: owner.ServerRoom.Benefits) : null;
        var running = (plan?.Machines.Count(machine => machine.Runs) ?? 0) + doc.Leases.Count;
        var unpaid = now.Cash < 0
            ? doc.Racks.Any(rack => rack.PoweredOn)
            : plan!.Machines.Any(machine => machine.Reason == "cash");
        return new RoomAudioForecast(running, unpaid);
    }
}