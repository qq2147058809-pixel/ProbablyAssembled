#nullable disable
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace PCExpansion;

// Only an explicit synchronous pass can reuse one hit; calls outside it raycast current UI.
internal static class UiPointer
{
    private static bool pointerPass, pointerRead;
    private static GameObject pointerHit;

    // Share only this synchronous late-update pass. Native hover callbacks at
    // other times must see the current UI, even within the same rendered frame.
    internal static void BeginPass() { pointerPass = true; pointerRead = false; pointerHit = null; }
    internal static void EndPass() { pointerPass = false; pointerRead = false; pointerHit = null; }


    internal static GameObject Target()
    {
        if (!pointerPass) return FindTarget();
        if (!pointerRead) { pointerHit = FindTarget(); pointerRead = true; }
        return pointerHit;
    }

    private static GameObject FindTarget()
    {
        var events = EventSystem.current;
        if (events == null || !events.isActiveAndEnabled) return null;
        var data = new PointerEventData(events) { position = Input.mousePosition };
        var hits = new System.Collections.Generic.List<RaycastResult>();
        events.RaycastAll(data, hits);
        for (var i = 0; i < hits.Count; i++)
            if (OwnedUiCleanup.IsAlive(hits[i].gameObject)) return hits[i].gameObject;
        return null;
    }


}
