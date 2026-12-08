using System.Collections.Generic;

namespace PCExpansion.Presentation.Collection;

// The selection is a custody record. The player sees the native item's number.
internal sealed class GalleryCabinet
{
    internal sealed class Copy
    {
        internal readonly string RecordId;
        internal readonly int ItemNumber;
        internal Copy(string recordId, int itemNumber) { RecordId = recordId; ItemNumber = itemNumber; }
    }

    internal bool Discovered;
    internal Copy? Displayed;
    internal readonly List<Copy> Stored = new();
    internal bool Known => Discovered || Displayed != null || Stored.Count != 0;

    internal Copy? Select(string? previous, int step = 0)
    {
        if (Displayed != null || Stored.Count == 0) return Displayed;
        var index = Stored.FindIndex(copy => copy.RecordId == previous);
        if (index < 0) return Stored[0];
        return Stored[(index + step + Stored.Count) % Stored.Count];
    }
}
