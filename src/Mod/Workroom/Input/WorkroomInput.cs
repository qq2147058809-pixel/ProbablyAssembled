using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PCExpansion;

// The manager gate precedes its per-handler key filtering and native drag changes.
// Stable frames only check the E/mouse gesture; inventory is read on that click.
internal sealed partial class WorkroomUiState
{
    private int checkedFrame = -1;
    private bool consumed;
    internal int ConsumedFrame { get; private set; } = -1;
    internal void MarkConsumed() => ConsumedFrame = Time.frameCount;

    internal void BeforeNativeInput()
    {
        if (!ReferenceEquals(WorkroomDriver.Current, Driver)) return;
        if (!Input.GetKey(KeyCode.E) || !Input.GetMouseButtonDown(0)) return;
        try
        {
            if (BatchServiceWorkroomHost.HasOpenWindow(Driver) && !Driver.BlocksSharedInput && !Driver.OwnsPanelMouse && GestureReady())
            {
                var item = RenderHandler.RaycastElement<GameItemElement>(Input.mousePosition, null);
                var hit = UiPointer.Target();
                var sameSurface = item != null && (hit == null || item.rectTransform != null &&
                    (hit.transform.IsChildOf(item.rectTransform) || item.rectTransform.IsChildOf(hit.transform)));
                if (sameSurface && BatchServiceWorkroomHost.TryUnloadItem(Driver, item!, () =>
                    { checkedFrame = Time.frameCount; consumed = true; MarkConsumed(); })) return;
            }
            if (Driver.ShopEntryVisible) HandleShopPress();
        }
        catch (Exception ex)
        {
            Core.Log?.Warning("[工作间快捷入口] " + ex);
            OperationNotices.Feedback(() => OperationNotices.Show(LanguageText.Get("workroom.shortcut_failed")));
        }
    }

    internal bool TryQuickReturn(string id, long epoch)
    {
        if (!ReferenceEquals(WorkroomDriver.Current, Driver)) return false;
        if (!Input.GetKey(KeyCode.E) || !Input.GetMouseButtonDown(0)) return false;
        if (!WorkroomNativeContext.InventoryTransferAllowed()) return false;
        if (checkedFrame == Time.frameCount && consumed) return true;
        if (!GestureReady() || !WorkroomNativeContext.InventoryTransferAllowed()) return false;
        var driver = Driver;
        if (!ReferenceEquals(WorkroomDriver.Current, driver)) return false;
        checkedFrame = Time.frameCount; consumed = true;
        MarkConsumed();
        try { driver.Placement.ReturnToShop(id, epoch); driver.NotifyStorage(); }
        catch (Exception ex) { Core.Log?.Warning("[工作间快捷归还] " + ex); Driver.Storage.Notify("failed"); }
        return true;
    }

    private bool GestureReady()
    {
        if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) ||
            Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt) ||
            Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) ||
            Input.compositionString.Length != 0 || Driver.OwnsTextInput ||
            Driver.AudioSettings.BlocksInput || Time.timeScale <= 0 || Interactable.isPaused ||
            (ItemMouseDragHandler.current?.Native().isDragging ?? false)) return false;
        var selected = EventSystem.current?.currentSelectedGameObject;
        return selected == null || selected.GetComponentInParent<TMP_InputField>() == null &&
            selected.GetComponentInParent<InputField>() == null;
    }

    internal bool AllowNativePress(System.Collections.Generic.ISet<KeyCode> keys)
    {
        if (!Input.GetKey(KeyCode.E)) return true;
        if (checkedFrame == Time.frameCount && consumed) return false;
        if (keys == null || !Input.GetMouseButtonDown(0) ||
            !keys.As<System.Collections.Generic.ICollection<KeyCode>>().Contains(KeyCode.Mouse0)) return true;
        return HandleShopPress();
    }

    private bool HandleShopPress()
    {
        // Native OnEventPress also enters here directly, without the manager's
        // BeforeNativeInput check. Forbidden scenes retain their native input.
        var driver = Driver;
        if (!ReferenceEquals(WorkroomDriver.Current, driver) || !driver.ShopEntryVisible || !WorkroomNativeContext.InventoryTransferAllowed()) return true;
        if (checkedFrame == Time.frameCount) return !consumed;
        checkedFrame = Time.frameCount; consumed = false;
        if (!GestureReady() || driver.OwnsPanelMouse || driver.IsolatesStoreRegion) return true;
        try
        {
            var events = EventSystem.current;
            if (events != null)
            {
                var selected = events.currentSelectedGameObject;
                if (selected != null && (selected.GetComponentInParent<TMP_InputField>() != null ||
                    selected.GetComponentInParent<InputField>() != null)) return true;
            }
            var item = RenderHandler.RaycastElement<GameItemElement>(Input.mousePosition, null);
            if (item == null) return true;
            var handbook = HandbookIds.IsNew(item.identifier);
            if (!handbook && !NativeInventoryAccess.CanTransfer(item)) return true;
            var hit = UiPointer.Target();
            // Native inventory artwork can itself be a UI raycast target. Only
            // an unrelated foreground surface blocks this item gesture.
            if (hit != null && (item.rectTransform == null ||
                !hit.transform.IsChildOf(item.rectTransform) && !item.rectTransform.IsChildOf(hit.transform))) return true;
            if (!ReferenceEquals(WorkroomDriver.Current, driver) || !driver.ShopEntryVisible || !WorkroomNativeContext.InventoryTransferAllowed()) return true;
            // Consume the gesture for every native handler, including a rejected full-room attempt.
            // Native release/reset handlers still run and E alone retains its original meaning.
            consumed = true;
            MarkConsumed();
            if (handbook) driver.Storage.NotifyHandbook();
            else driver.Placement.TransferToRoom(item, driver.Storage.State.Epoch);
            driver.NotifyStorage();
        }
        catch (Exception ex)
        {
            Core.Log?.Warning("[工作间快捷转移] " + ex);
            OperationNotices.Feedback(() => OperationNotices.Show(LanguageText.Get("workroom.shortcut_failed")));
        }
        return !consumed;
    }
}

// Native UpdatePress can be inlined. Keep the complete native manager update.
[HarmonyPatch(typeof(InputActionManager), "Update")]
internal static class WorkroomQuickTransferInputPatch
{
    private static void Prefix() {
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) {  return; }
        ui.UiState.BeforeNativeInput();
    }
}

// Only initiation is gated. Native release/reset/abort paths retain ownership
// of their pointers and ghosts and always finish their normal cleanup.
[HarmonyPatch]
internal static class WorkroomShopItemPressPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        var arguments = new[] { typeof(System.Collections.Generic.ISet<KeyCode>) };
        foreach (var type in new[] { typeof(ItemMouseDragHandler), typeof(ItemMouseDoubleClickHandler),
            typeof(ItemSelectHandler), typeof(ItemQuickTransferHandler),
            typeof(ItemQuickTransferAltHandler), typeof(ItemQuickTransferAltHandler1) })
            yield return ModReflect.Target(type, "OnEventPress", arguments) ??
                throw new MissingMethodException(type.FullName, "OnEventPress");
    }
    private static bool Prefix(System.Collections.Generic.ISet<KeyCode> __0) {
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) {  return true; }
        return ui.InputLease.AllowShopItemPress(__0) && ui.UiState.AllowNativePress(__0);
    }
}

[HarmonyPatch(typeof(ItemMouseDoubleClickHandler))]
internal static class WorkroomShopItemActionPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        foreach (var name in new[] { "DoubleClickAction", "OpenContentAction", "OpenExamineAction" })
            yield return AccessTools.DeclaredMethod(typeof(ItemMouseDoubleClickHandler), name,
                new[] { typeof(GameItem), typeof(Vector2) }) ??
                throw new MissingMethodException(typeof(ItemMouseDoubleClickHandler).FullName, name);
    }
    private static bool Prefix(GameItem __0) {
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) {  return true; }
        return ui.InputLease.AllowShopItem(__0);
    }
}

[HarmonyPatch(typeof(ItemSelectHandler))]
internal static class WorkroomShopItemSelectPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        foreach (var name in new[] { "TrySelectItem", "TryEquipItem", "SelectItem" })
            yield return AccessTools.DeclaredMethod(typeof(ItemSelectHandler), name, new[] { typeof(GameItem) }) ??
                throw new MissingMethodException(typeof(ItemSelectHandler).FullName, name);
    }
    private static bool Prefix(GameItem __0) {
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) {  return true; }
        return ui.InputLease.AllowShopItem(__0);
    }
}

[HarmonyPatch(typeof(ItemMouseDragHandler), "StartDrag", new Type[] { })]
internal static class WorkroomShopItemDragStartPatch
{
    private static bool Prefix(ItemMouseDragHandler __instance) {
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) {  return true; }
        return ui.InputLease.AllowShopItem(__instance.Native().currentItem);
    }
}

[HarmonyPatch(typeof(PixelWindow), nameof(PixelWindow.ToFront), new[] { typeof(bool) })]
internal static class WorkroomShopWindowFrontPatch
{
    private static bool Prefix(PixelWindow __instance) {
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) {  return true; }
        return ui.InputLease.AllowShopWindow(__instance);
    }
}
