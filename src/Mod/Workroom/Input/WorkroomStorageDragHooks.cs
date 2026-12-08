using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace PCExpansion;

/// <summary>只过滤子窗口自身的按下和滚轮；原版释放、移动和更新继续运行。</summary>
[HarmonyPatch(typeof(InputActionHandler), "UpdatePress")]
internal static class WorkroomPanelPressPatch
{
    private static void Prefix(ref System.Collections.Generic.ISet<KeyCode> __0)
    {
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) {  return; }
        var mouse = ui.OwnsPanelMouse;
        var escape = ui.OwnsPanelEscape;
        if ((!mouse && !escape) || __0 == null) return;
        var keys = __0.As<System.Collections.Generic.ICollection<KeyCode>>();
        if (keys.Count == 0) return;
        var filtered = new System.Collections.Generic.HashSet<KeyCode>();
        foreach (var key in __0)
        {
            if (mouse && key >= KeyCode.Mouse0 && key <= KeyCode.Mouse6) continue;
            if (escape && key == KeyCode.Escape) continue;
            filtered.Add(key);
        }
        // Never mutate the manager's set: all handlers share it in this frame.
        __0 = filtered;
    }
}

[HarmonyPatch(typeof(InputActionHandler), "UpdateMouseScroll")]
internal static class WorkroomPanelScrollPatch
{
    private static bool Prefix() {
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) {  return true; }
        return !ui.OwnsPanelScroll;
    }
}

/// <summary>EndDrag也会被取消/reset调用；仅在真实鼠标释放作用域中存入。</summary>
[HarmonyPatch(typeof(ItemMouseDragHandler), "OnEventRelease")]
internal static class WorkroomStorageReleasePatch
{
    [ThreadStatic] internal static UiReference Handler;
    private static void Prefix(ItemMouseDragHandler __instance,
        System.Collections.Generic.ISet<KeyCode> __0, out UiReference __state)
    {
        __state = Handler;
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) return;
        var key = __instance.Native().lastMouseClickedKey;
        Handler = key >= KeyCode.Mouse0 && key <= KeyCode.Mouse6 && __0 != null &&
            __0.As<System.Collections.Generic.ICollection<KeyCode>>().Contains(key)
            ? __instance.ReferenceKey() : UiReference.Zero;
    }
    private static Exception? Finalizer(Exception? __exception, UiReference __state)
    {
        Handler = __state; return __exception;
    }
}

[HarmonyPatch(typeof(ItemMouseDragHandler), "EndDrag")]
internal static class WorkroomStorageDragPatch
{
    [ThreadStatic] private static UiReference handling;

    private static bool Prefix(ItemMouseDragHandler __instance, out (WorkroomDriver? Invalid, BatchServiceDashboard? Service, GameItemElement? Item) __state)
    {
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) { __state = default; return true; }
        __state = default;
        if (handling == __instance.ReferenceKey()) return false;
        var item = __instance.Native().currentItem;
        if (!__instance.Native().isDragging || item == null) return true;
        var release = WorkroomStorageReleasePatch.Handler == __instance.ReferenceKey() && Input.GetKeyUp(__instance.Native().lastMouseClickedKey);
        var turbo = ProductionCycleMachine.IsTurboTool(item.identifier);
        var production = ProductionCycleDashboard.DropTarget(ui, Input.mousePosition, out var service, openBody: release, includePackager: turbo);
        var target = service != null || production != null || ui.HitShopStorage(Input.mousePosition);
        if (!target && !ui.HitShopStorageWindow(Input.mousePosition)) return true;
        var cleanupComplete = ClearTarget(__instance);
        if (!target)
        {
            // Native EndDrag restores the item before we report the rejected
            // title/filter-area drop. Never interrupt its restoration tail.
            __state.Invalid = WorkroomStorageReleasePatch.Handler == __instance.ReferenceKey() &&
                Input.GetKeyUp(__instance.Native().lastMouseClickedKey) ? ui : null;
            return true;
        }
        // Cancellation over our window must restore the source, never store it.
        if (WorkroomStorageReleasePatch.Handler != __instance.ReferenceKey() ||
            !Input.GetKeyUp(__instance.Native().lastMouseClickedKey)) return true;

        ui.UiState.MarkConsumed();
        if (HandbookIds.IsNew(item.identifier))
        {
            ui.Storage.NotifyHandbook();
            ui.NotifyStorage();
            return true; // Let native EndDrag restore the book to its original slot.
        }
        var machine = service?.Machine ?? production?.Machine;
        if (machine != null && ProductionCycleDashboard.IsEquipment(item.identifier))
        {
            var bay = ProductionCycleDashboard.EquipmentBay(machine, item);
            var slot = bay.TryFindOneValidInventorySlot(item);
            if (slot == null || !slot.IsValid() || slot.targetItem != null) ui.Storage.Notify("invalid_position");
            else
            {
                __instance.Native().lastSlot = slot;
                __instance.Native().lastInventory = bay;
            }
            return true;
        }
        if (turbo && service != null)
        {
            ui.Storage.Notify("invalid_position");
            return true;
        }
        if (service != null)
        {
            // EndDrag restores the native pose before the queue captures its source.
            __state.Service = service;
            __state.Item = item;
            return true;
        }
        var source = item.parentInventory;
        var count = item.unitCount;
        var previousMessage = ui.Storage.Message;
        var previousMessageUntil = ui.Storage.MessageUntil;
        var original = true;
        var previousHandling = handling;
        handling = __instance.ReferenceKey();
        try
        {
            if (production != null)
            {
                if (turbo)
                {
                    if (NativeInventoryAccess.CanTransfer(item)) ProductionCycleMachine.UseTurbo(ui, production.Machine, item);
                    else ui.Storage.Notify("invalid_position");
                }
                else original = !production.DropNative(item);
            }
            else original = !ui.Placement.StoreNative(item);
            // A callback can mutate before throwing. Only a proven unchanged
            // source may use native EndDrag's no-target restoration tail.
            if (original)
                original = !item.IsDestroyed() && item.unitCount == count && WorkroomStorage.Contains(source, item);
        }
        catch (Exception ex)
        {
            Core.Log?.Error("储物拖放异常，回读来源并停止落位：" + ex);
            try { original = !item.IsDestroyed() && item.unitCount == count && WorkroomStorage.Contains(source, item); }
            catch (Exception checkError)
            {
                original = false;
                Core.Log?.Error("储物拖放无法复核原物归属，结束本次拖放：" + checkError);
            }
            OperationNotices.Feedback(() =>
            {
                ui.Storage.Notify("failed");
                production?.ReportKeptInput(item.uniqueId);
            });
        }
        finally
        {
            try
            {
                cleanupComplete &= original ? ClearTarget(__instance) : Stop(__instance, item);
            }
            finally { handling = previousHandling; }
        }
        if (!cleanupComplete && ReferenceEquals(WorkroomDriver.Current, ui))
            OperationNotices.Feedback(() => ui.Storage.NotifyText(LanguageText.Get("workroom.drag.cleanup_failed")));
        if (ui.Storage.MessageUntil != previousMessageUntil || ui.Storage.Message != previousMessage)
            ui.NotifyStorage();
        return original;
    }

    private static void Postfix((WorkroomDriver? Invalid, BatchServiceDashboard? Service, GameItemElement? Item) __state)
    {
        if (__state.Invalid != null && ReferenceEquals(WorkroomDriver.Current, __state.Invalid))
            __state.Invalid.Storage.Notify("invalid_position");
        if (__state.Service != null && __state.Item != null && !__state.Item.IsDestroyed())
            __state.Service.QueueNative(__state.Item);
    }

    private static bool ClearTarget(ItemMouseDragHandler drag)
    {
        // The native target preview belongs to this drag handler. Drop over
        // our window must remove its previous inventory placement highlight.
        var complete = true;
        try { drag.Native().highlightManager?.Clear(); }
        catch (Exception ex) { complete = false; Core.Log?.Warning("储物拖放落点预览清理失败：" + ex); }
        drag.Native().lastItem = null; drag.Native().lastInventory = null; drag.Native().lastSlot = null;
        return complete;
    }

    private static bool Stop(ItemMouseDragHandler drag, GameItemElement item)
    {
        var complete = true;
        // AbortDrag alone omits live fake-background restoration. A detached
        // candidate belongs to the storage cleanup transaction, not to EndDrag.
        try
        {
            if (!item.IsDestroyed()) item.ToggleFakeBackground(false, 1, 1);
        }
        catch (Exception ex) { complete = false; Core.Log?.Warning("储物拖放背景清理待检查：" + ex.Message); }
        drag.Native().isDragging = false;
        try { drag.Native().AbortDrag(); }
        catch (Exception ex) { complete = false; Core.Log?.Warning("储物拖放手势清理异常：" + ex.Message); }
        finally
        {
            drag.Native().isDragging = false;
            complete &= ClearTarget(drag);
            drag.Native().currentItem = null;
            drag.Native().lastMouseClickedKey = KeyCode.None;
        }
        return complete;
    }
}

/// <summary>多选的结束入口独立于单件拖动；只接受对应鼠标键的真实释放。</summary>
[HarmonyPatch(typeof(ItemMultiSelectHandler), "OnEventRelease")]
internal static class WorkroomStorageGroupReleasePatch
{
    [ThreadStatic] internal static UiReference Handler;
    [HarmonyPriority(Priority.First)]
    private static void Prefix(ItemMultiSelectHandler __instance,
        System.Collections.Generic.ISet<KeyCode> __0, out UiReference __state)
    {
        __state = Handler;
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) return;
        var key = __instance.key;
        Handler = key >= KeyCode.Mouse0 && key <= KeyCode.Mouse6 && __0 != null &&
            __0.As<System.Collections.Generic.ICollection<KeyCode>>().Contains(key)
            ? __instance.ReferenceKey() : UiReference.Zero;
    }

    private static Exception? Finalizer(Exception? __exception, UiReference __state)
    {
        Handler = __state; return __exception;
    }
}

[HarmonyPatch(typeof(ItemMultiSelectHandler), "EndGroupDrag")]
internal static class WorkroomStorageGroupDragPatch
{
    [ThreadStatic] private static UiReference handling;

    // A successful reset must release every native reference before Store can
    // destroy the first wrapper. Null collections are an unknown reset result.
    internal static bool ResetComplete(ItemMultiSelectHandler handler) => (int)handler.Native().state == 0 &&
        handler.Native().selectedItems != null && handler.Native().selectedItems.Count == 0 &&
        handler.Native().selectedHomes != null && handler.Native().selectedHomes.Count == 0 &&
        handler.Native().dragOffsets != null && handler.Native().dragOffsets.Count == 0 &&
        handler.Native().selectionHighlights != null && handler.Native().selectionHighlights.Count == 0 &&
        handler.Native().hoverInventory == null && handler.Native().hoverItem == null &&
        handler.Native().hoverInventoryNodes != null && handler.Native().hoverInventoryNodes.Count == 0 &&
        handler.Native().hoverHighlightNodes != null && handler.Native().hoverHighlightNodes.Count == 0 &&
        !handler.Native().precisePlacementActive && handler.Native().precisePreviewNodes != null && handler.Native().precisePreviewNodes.Count == 0 &&
        handler.Native().BandReset;

    private static bool Prefix(ItemMultiSelectHandler __instance)
    {
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) {  return true; }
        if (handling == __instance.ReferenceKey()) return false;
        if ((int)__instance.Native().state != 5) return true;
        var point = Input.mousePosition;
        var accepts = ui.HitShopStorage(point);
        if (!accepts && !ui.HitShopStorageWindow(point) && ProductionCycleDashboard.DropTarget(ui, point, out var service, openBody: false) == null && service == null) return true;
        var release = WorkroomStorageGroupReleasePatch.Handler == __instance.ReferenceKey() && Input.GetKeyUp(__instance.key);
        var epoch = ui.Storage.State.Epoch;
        var candidates = new List<WorkroomStorage.NativeDrop>();
        var complete = true;
        ui.UiState.MarkConsumed();
        var previousHandling = handling;
        handling = __instance.ReferenceKey();
        try
        {
            // Snapshot the entire command before resetting. A partial/unknown
            // snapshot only restores the gesture and never consumes an item.
            if (accepts && release)
            {
                try
                {
                    var seen = new HashSet<UiReference>();
                    foreach (var item in __instance.Native().selectedItems)
                    {
                        if (item == null) throw new InvalidOperationException("群拖选中引用缺失，禁止收纳。");
                        if (!seen.Add(item.ReferenceKey())) continue;
                        if (!__instance.Native().selectedHomes.TryGetValue(item, out var home) || home == null ||
                            !WorkroomStorage.Contains(home, item))
                            throw new InvalidOperationException("群拖来源无法完整确认，禁止收纳。");
                        candidates.Add(new WorkroomStorage.NativeDrop(item, home));
                    }
                }
                catch (Exception ex)
                { complete = false; Core.Log?.Error("群拖快照未完成，仅恢复原版手势：" + ex); }
            }
            // OnEventReset restores live ghosts first, then clears highlights,
            // homes/offsets and drop targets, and finally returns state to Idle.
            __instance.Native().OnEventReset();
            if (!ResetComplete(__instance))
                throw new InvalidOperationException("群拖重置未完整释放原版引用，禁止收纳。");
            if (accepts && release && complete)
                ui.Storage.StoreShopGroup(candidates, epoch, __instance.ReferenceKey());
            else if (!complete) ui.Storage.Notify("source_changed");
            else if (!accepts && release) ui.Storage.Notify("invalid_position");
        }
        catch (Exception ex)
        {
            // Do not force ClearSelection/state after a failed native reset.
            // The remaining references keep their native owner for retry.
            Core.Log?.Error("群拖入箱中止；未交接物品由原版来源保管：" + ex);
            ui.Storage.Notify("recovery");
        }
        finally { handling = previousHandling; }
        ui.NotifyStorage();
        // Header/cancel/refusal must not run the old inventory placement tail.
        return false;
    }
}
