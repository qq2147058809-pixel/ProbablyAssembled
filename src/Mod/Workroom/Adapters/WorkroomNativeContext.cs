#nullable disable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace PCExpansion;

// Current native scene, gesture and inventory admission facts; no persistent snapshot.
internal static class WorkroomNativeContext
{
    internal static PlayerStore ExistingStore()
    {
        if (!PlayerStore.IsInstanceExist()) return null;
        var store = NativeGameAccess.ExistingStore;
        var scene = EmporiumEntry.Instance;
        return store != null && scene != null && store.Native().gridInv != null &&
            ((scene.isActiveAndEnabled && scene.gameObject.activeInHierarchy) ||
             (WorkroomDriver.Current?.InputLease.LeaseHeld == true && WorkroomDriver.Current.InputLease.SameStore())) ? store : null;
    }

    private static long nextAdmissionErrorAt;

    // Native shop inventories remain alive outside. Admission follows the
    // actual map/scene state, including both sides of a location transition.
    // Identity recovery uses Inventories directly and must not use this gate.
    internal static bool InventoryTransferAllowed()
    {
        try
        {
            var map = MapUIManager.Instance;
            var store = NativeGameAccess.ExistingStore;
            return store != null && map != null && store.playerLocation == PlayerStore.PlayerLocation.IN_STORE &&
                !map.isOutside && !map.Native().inTransit &&
                (map.UIScavengingPanel == null || !map.UIScavengingPanel.activeInHierarchy) &&
                (map.scavengingScene == null || !map.scavengingScene.activeInHierarchy);
        }
        catch (Exception ex)
        {
            var now = NativeGameAccess.Clock;
            if (now >= nextAdmissionErrorAt)
            {
                nextAdmissionErrorAt = now + 10000;
                Core.Log?.Warning("工作间无法读取原版位置或界面状态，本次禁止转移：" + ex);
            }
            return false;
        }
    }

    internal static bool EventsReady(EventSystem events) => events != null &&
        events.isActiveAndEnabled && events.currentInputModule != null;

    internal static bool PendingGesture(bool allowStableSelection = false)
    {
        if (WorkroomDriver.Current?.RoomSelectionActive == true && !allowStableSelection) return true;
        var multi = ItemMultiSelectHandler.current;
        if (multi != null && (int)multi.Native().state != 0 && !(allowStableSelection && (int)multi.Native().state == 3)) return true;
        var drag = ItemMouseDragHandler.current;
        if (drag != null && (drag.Native().isDragging || drag.Native().currentItem != null)) return true;
        if (UIDragHandler.isDraggingAnyUI || NativeGameAccess.CurrentUiDragger != null) return true;
        var selection = ItemSelectHandler.current;
        if (selection != null && (selection.Native().isEquipped || selection.Native().currentItem != null)) return true;
        var quick = ItemQuickTransferHandler.current;
        if (quick != null && quick.Native().currentItem != null && !InputNeutral()) return true;
        var alt = ItemQuickTransferAltHandler.current;
        if (alt != null && alt.Native().currentItem != null && !InputNeutral()) return true;
        var alt1 = ItemQuickTransferAltHandler1.current;
        return alt1 != null && alt1.Native().currentItem != null && !InputNeutral();
    }

    internal static bool InputNeutral()
    {
        // UI ownership follows the mouse gesture, not unrelated keyboard holds.
        // Keep the release edge so its native cleanup finishes before transition.
        for (var i = 0; i < 7; i++)
            if (Input.GetMouseButton(i) || Input.GetMouseButtonDown(i) || Input.GetMouseButtonUp(i)) return false;
        return true;
    }

    internal static void RecoverIdleQuickTransfer()
    {
        if (!InputNeutral()) return;
        static bool Released(KeyCode key) => key == KeyCode.None ||
            (!Input.GetKey(key) && !Input.GetKeyDown(key) && !Input.GetKeyUp(key));
        var quick = ItemQuickTransferHandler.current;
        if (quick != null && Released(quick.key) && Released(quick.quickTransferKey) &&
            (quick.Native().isQuickTransfer || quick.Native().currentItem != null)) quick.Native().OnEventReset();
        var alt = ItemQuickTransferAltHandler.current;
        if (alt != null && Released(alt.key) && Released(alt.quickTransferKey) &&
            (alt.Native().isQuickTransfer || alt.Native().currentItem != null)) alt.Native().OnEventReset();
        var shift = ItemQuickTransferAltHandler1.current;
        if (shift != null && Released(shift.key) && Released(shift.quickTransferKey) &&
            (shift.Native().isQuickTransfer || shift.Native().currentItem != null)) shift.Native().OnEventReset();
    }

    // Read only at a storage request/timeout, never in the per-frame gate.
    internal static string GestureState()
    {
        try
        {
            var multi = ItemMultiSelectHandler.current;
            var drag = ItemMouseDragHandler.current;
            var select = ItemSelectHandler.current;
            return "frame=" + Time.frameCount + "; multi=" + (multi == null ? "none" : ((int)multi.Native().state).ToString()) +
                "; drag=" + (drag?.Native().isDragging ?? false) + "/item=" + (drag?.Native().currentItem != null) +
                "; uiDrag=" + UIDragHandler.isDraggingAnyUI + "/owner=" + (NativeGameAccess.CurrentUiDragger != null) +
                "; select=" + (select?.Native().isEquipped ?? false) + "/item=" + (select?.Native().currentItem != null) +
                "; quick=" + (ItemQuickTransferHandler.current?.Native().isQuickTransfer ?? false) +
                "; alt=" + (ItemQuickTransferAltHandler.current?.Native().isQuickTransfer ?? false) +
                "; alt1=" + (ItemQuickTransferAltHandler1.current?.Native().isQuickTransfer ?? false) +
                "; roomSelection=" + (WorkroomDriver.Current?.RoomSelectionActive == true);
        }
        catch (Exception ex) { return "state-unreadable=" + ex.GetType().Name; }
    }

    internal static Rect StoreViewport()
    {
        var width = LetterboxManager.GameAreaWidth;
        var height = LetterboxManager.GameAreaHeight;
        if (width > 0 && height > 0)
            return new Rect(LetterboxManager.GameAreaX, LetterboxManager.GameAreaY, width, height);
        return new Rect(0, 0, Screen.width, Screen.height);
    }

    internal static List<Canvas> RegisteredLetterboxCanvases()
    {
        var manager = LetterboxManager.Instance;
        return OwnedUiCleanup.IsAlive(manager) ? manager.Native().convertedCanvases : null;
    }

    internal static void ForgetLetterboxCanvases(Canvas key, Canvas room, Canvas black)
    {
        // Reclaim only our registrations. Repeated native conversion must not grow its list.
        if (ReferenceEquals(key, null) && ReferenceEquals(room, null) && ReferenceEquals(black, null)) return;
        var canvases = RegisteredLetterboxCanvases();
        if (canvases == null) return;
        var keyPointer = ReferenceEquals(key, null) ? UiReference.Zero : key.ReferenceKey();
        var roomPointer = ReferenceEquals(room, null) ? UiReference.Zero : room.ReferenceKey();
        var blackPointer = ReferenceEquals(black, null) ? UiReference.Zero : black.ReferenceKey();
        for (var i = canvases.Count - 1; i >= 0; i--)
        {
            var canvas = canvases[i];
            if (ReferenceEquals(canvas, null)) continue;
            var pointer = canvas.ReferenceKey();
            if (pointer == keyPointer || pointer == roomPointer || pointer == blackPointer) canvases.RemoveAt(i);
        }
    }
}

// Owned by one driver. Only the native conversion callback supplies a batch.
internal sealed class LetterboxCanvasBatch
{
    private readonly HashSet<UiReference> owned = new();
    private readonly Predicate<Canvas> isOwned;

    internal LetterboxCanvasBatch() => isOwned = canvas => owned.Contains(canvas.ReferenceKey());

    internal static void CollectOrForget(LetterboxCanvasBatch batch, Canvas first, Canvas second = null, Canvas third = null)
    {
        if (batch == null)
        {
            WorkroomNativeContext.ForgetLetterboxCanvases(first, second, third);
            return;
        }
        if (!ReferenceEquals(first, null)) batch.owned.Add(first.ReferenceKey());
        if (!ReferenceEquals(second, null)) batch.owned.Add(second.ReferenceKey());
        if (!ReferenceEquals(third, null)) batch.owned.Add(third.ReferenceKey());
    }

    internal void Flush()
    {
        if (owned.Count != 0) WorkroomNativeContext.RegisteredLetterboxCanvases()?.RemoveAll(isOwned);
    }

    internal void Clear() => owned.Clear();
}
