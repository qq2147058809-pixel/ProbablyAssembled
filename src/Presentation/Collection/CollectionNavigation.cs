using System;

namespace PCExpansion.Presentation.Collection;

/// <summary>Only gestures and visible fade animation. No storage or native objects.</summary>
internal sealed class CollectionNavigation
{
    internal bool Gallery { get; private set; }
    internal int Selected { get; private set; }
    internal bool HasSelection { get; private set; }
    internal bool Closeup { get; private set; }
    internal bool Moving => phase != 0;
    internal float Opacity { get; private set; }
    private int phase, escapeFrame = -1;
    private float elapsed;
    private bool targetCloseup;

    internal bool Click(int slot)
    {
        if (Moving || Closeup || slot is < 0 or >= 15) return false;
        var again = HasSelection && slot == Selected;
        Selected = slot;
        HasSelection = true;
        if (again) { Begin(true); return true; }
        return false;
    }

    // These buttons belong to the overview, which is itself hidden in closeup.
    internal (bool Right, bool Left) OverviewSigns(bool enabled) => (enabled && !Gallery, enabled && Gallery);

    internal bool SwitchHall(bool gallery)
    {
        if (Moving || Closeup || Gallery == gallery) return false;
        Gallery = gallery;
        HasSelection = false;
        Selected = 0;
        return true;
    }

    internal void Step(int direction)
    {
        if (Closeup && !Moving) Selected = (Selected + direction + 15) % 15;
    }

    internal void Begin(bool closeup)
    {
        if (Moving || closeup == Closeup) return;
        targetCloseup = closeup; phase = 1; elapsed = 0;
    }

    // True means the room itself may close. A second handler in this frame cannot repeat it.
    internal bool Escape(int frame)
    {
        if (escapeFrame == frame) return false;
        escapeFrame = frame;
        if (Moving) return false;
        if (Closeup) { Begin(false); return false; }
        return true;
    }

    internal void Tick(float delta, bool neutral)
    {
        if (!Moving) return;
        elapsed += (!float.IsNaN(delta) && !float.IsInfinity(delta)) ? Math.Clamp(delta, 0, .1f) : 0;
        if (phase == 1)
        {
            Opacity = Math.Min(1, elapsed/.14f);
            if (Opacity < 1 || !neutral) return;
            Closeup = targetCloseup; phase = 2; elapsed = 0;
        }
        else
        {
            Opacity = Math.Max(0, 1-elapsed/.14f);
            if (Opacity <= 0 && neutral) phase = 0;
        }
    }

    internal void Reset()
    {
        Gallery = false; HasSelection = false; Selected = 0; Closeup = targetCloseup = false;
        phase = 0; elapsed = Opacity = 0; escapeFrame = -1;
    }
}
