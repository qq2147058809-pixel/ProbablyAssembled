using System;

namespace PCExpansion;

/// <summary>Shared workroom cue interface. Its version is independent of the mod release version.
/// Call on the game thread after a committed action; namespace eventId by producer and command.
/// Region music/ambience and inventory ownership remain with the provider.</summary>
public static class WorkroomAudioApi
{
    public const int ApiVersion = 1;
    public static bool Supports(string cue) => RoomAudioCues.Supports(cue);
    public static bool TryPlay(string cue, string eventId)
    {
        var runtime = WorkroomDriver.Current?.RoomAudio;
        return runtime != null && runtime.TryPlay(cue, eventId);
    }
}
