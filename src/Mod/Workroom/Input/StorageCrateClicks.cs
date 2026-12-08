using UnityEngine;

namespace PCExpansion;

// Rows are recycled when scrolling. Keep the physical record and its save epoch through release.
internal sealed class StorageCrateClicks
{
    private string? pressed, previous;
    private long epoch;
    private Vector2 origin;
    private float previousTime;
    internal bool Pending => pressed != null;

    internal void Press(string? id, long generation, Vector2 point)
    {
        if (id == null || previous != id || epoch != generation) Cancel();
        pressed = id;
        epoch = generation;
        origin = point;
    }

    internal void Move(Vector2 point, float threshold)
    {
        if (Pending && (point - origin).sqrMagnitude >= threshold * threshold) Cancel();
    }

    internal bool Release(string? id, long generation, float time, float interval)
    {
        if (pressed == null || pressed != id || epoch != generation) { Cancel(); return false; }
        pressed = null;
        if (previous == id && time >= previousTime && time - previousTime <= interval)
        { Cancel(); return true; }
        previous = id;
        previousTime = time;
        return false;
    }

    internal void Cancel() { pressed = previous = null; }
}
