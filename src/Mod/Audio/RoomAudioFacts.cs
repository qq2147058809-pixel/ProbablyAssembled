using System;

namespace PCExpansion;

// Observe must read only cheap current revisions/cash. Evaluate owns the real
// machine/network/benefit forecast and must reject a changed observation. Audio
// never settles income, modifies machines, or invents an unconfigured forecast.
internal interface IRoomAudioFacts
{
    RoomAudioObservation Observe();
    RoomAudioForecast Evaluate(RoomAudioObservation observation);
}

internal readonly struct RoomAudioObservation
{
    internal readonly long MachineRevision, StorageRevision;
    internal readonly int Cash;
    internal readonly bool Ready, HasNetworkDay;
    internal RoomAudioObservation(long machineRevision, long storageRevision, int cash, bool ready, bool hasNetworkDay)
    { MachineRevision = machineRevision; StorageRevision = storageRevision; Cash = cash; Ready = ready; HasNetworkDay = hasNetworkDay; }
}

internal readonly struct RoomAudioForecast
{
    internal readonly int Running;
    internal readonly bool Unpaid;
    internal RoomAudioForecast(int running, bool unpaid)
    {
        if (running < 0) throw new ArgumentOutOfRangeException(nameof(running));
        Running = running; Unpaid = unpaid;
    }
}

