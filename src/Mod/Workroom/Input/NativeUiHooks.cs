#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;

namespace PCExpansion;

// Owns validation of the exact native patches needed for UI/input admission.
internal static class NativeUiHooks
{
    private static readonly HashSet<Type> installed = new();
    private static readonly Type[] required = { typeof(WorkroomInputPatch), typeof(WorkroomStorageTextKeysPatch), typeof(WorkroomStoreUiPatch),
        typeof(WorkroomStoreTickPatch), typeof(WorkroomToolPatch), typeof(WorkroomDragPatch),
        typeof(WorkroomWindowsPatch), typeof(WorkroomLetterboxPatch),
        typeof(WorkroomArmPatch), typeof(WorkroomPanelPressPatch),
        typeof(WorkroomPanelScrollPatch), typeof(WorkroomStorageReleasePatch), typeof(WorkroomStorageDragPatch),
        typeof(WorkroomShopInteractablePatch), typeof(WorkroomShopUiInteractablePatch), typeof(WorkroomShopWindowPatch),
        typeof(WorkroomShopWindowFrontPatch), typeof(WorkroomShopItemPressPatch), typeof(WorkroomShopItemActionPatch),
        typeof(WorkroomShopItemDragStartPatch), typeof(WorkroomShopItemSelectPatch),
        typeof(WorkroomStorageGroupReleasePatch), typeof(WorkroomStorageGroupDragPatch),
        typeof(WorkroomMultiSelectPressPatch), typeof(WorkroomMultiSelectReleasePatch), typeof(WorkroomMultiSelectMovePatch), typeof(WorkroomMultiSelectUpdatePatch),
        typeof(WorkroomUiStartupPatch), typeof(WorkroomEntryHoverClickPatch),
        typeof(WorkroomEntryTooltipPatch), typeof(WorkroomEntryTooltipShowPatch) };
    internal static bool Ready
    {
        get { foreach (var type in required) if (!installed.Contains(type)) return false; return true; }
    }

    internal static void ValidateInstalled(string owner)
    {
        installed.Clear();
        foreach (var type in required) PatchInstalled(type, owner);
        ReportPatchStatus();
        if (!Ready) throw new InvalidOperationException("正式工作间原生接入补丁不完整。");
    }

    private static void PatchInstalled(Type type, string owner)
    {
        var targets = type.GetMethod("TargetMethods", BindingFlags.Static | BindingFlags.NonPublic);
        IEnumerable<MethodBase> expected;
        if (targets != null) expected = (IEnumerable<MethodBase>)targets.Invoke(null, null);
        else
        {
            Type declaringType = null;
            string methodName = null;
            Type[] arguments = null;
            foreach (HarmonyPatch patch in type.GetCustomAttributes(typeof(HarmonyPatch), false))
            {
                declaringType = patch.info.declaringType ?? declaringType;
                methodName = patch.info.methodName ?? methodName;
                arguments = patch.info.argumentTypes ?? arguments;
            }
            expected = new[] { AccessTools.DeclaredMethod(declaringType, methodName, arguments) };
        }
        var count = 0;
        foreach (var method in expected)
        {
            // PatchClassProcessor returns replacement methods. Query the
            // original target's registry and require this class's own patches.
            if (method == null || !ClassPatchesInstalled(type, owner, HarmonyLib.Harmony.GetPatchInfo(method)))
            {
                Core.Log?.Warning("[工作间接入] 缺少本类补丁登记：" + type.Name + " / " + method);
                return;
            }
            count++;
            Core.Debug("[工作间接入] 已安装具体目标：" + type.Name + " / " + method.DeclaringType?.FullName + "." + method);
        }
        if (count == 0) return;
        installed.Add(type);
    }

    private static bool ClassPatchesInstalled(Type type, string owner, Patches patches)
    {
        if (patches == null || string.IsNullOrEmpty(owner)) return false;
        var count = 0;
        return DeclaredPatchesInstalled(type, owner, "Prefix", typeof(HarmonyPrefix), patches.Prefixes, ref count) &&
            DeclaredPatchesInstalled(type, owner, "Postfix", typeof(HarmonyPostfix), patches.Postfixes, ref count) &&
            DeclaredPatchesInstalled(type, owner, "Transpiler", typeof(HarmonyTranspiler), patches.Transpilers, ref count) &&
            DeclaredPatchesInstalled(type, owner, "Finalizer", typeof(HarmonyFinalizer), patches.Finalizers, ref count) && count > 0;
    }

    private static bool DeclaredPatchesInstalled(Type type, string owner, string name, Type attribute,
        IEnumerable<Patch> patches, ref int count)
    {
        foreach (var method in type.GetMethods(BindingFlags.Static | BindingFlags.Public |
            BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
        {
            if (method.Name != name && !method.IsDefined(attribute, false)) continue;
            count++;
            var found = false;
            foreach (var patch in patches)
                if (patch.owner == owner && patch.PatchMethod == method) { found = true; break; }
            if (!found) return false;
        }
        return true;
    }

    private static void ReportPatchStatus()
    {
        var status = "[工作间接入] 补丁登记核对：" + installed.Count + "/" + required.Length + " 类。";
        if (Ready) Core.Debug(status);
        else Core.Log?.Warning(status + "工作间接入未就绪。");
    }

}

[HarmonyPatch(typeof(Arm), "Update")]
internal static class WorkroomArmPatch
{
    private static bool Prefix() {
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) {  return true; }
        return !ui.BlocksNativeInput;
    }
}

// These are concrete original native methods, independently dispatched by the
// EventSystem. Suppress only targets belonging to the captured shop region.
[HarmonyPatch(typeof(Interactable))]
internal static class WorkroomShopInteractablePatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        foreach (var name in new[] { "OnPointerClick", "HandleClick", "OnClick", "OnDoubleClick" })
            yield return AccessTools.DeclaredMethod(typeof(Interactable), name) ??
                throw new MissingMethodException(typeof(Interactable).FullName, name);
    }
    private static bool Prefix(Interactable __instance) {
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) {  return true; }
        return ui.InputLease.AllowShopInteraction(__instance);
    }
}

[HarmonyPatch(typeof(InteractableUI), "UnityEngine.EventSystems.IPointerClickHandler.OnPointerClick")]
internal static class WorkroomShopUiInteractablePatch
{
    private static bool Prefix(InteractableUI __instance) {
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) {  return true; }
        return ui.InputLease.AllowShopInteraction(__instance);
    }
}

[HarmonyPatch(typeof(PixelWindow))]
internal static class WorkroomShopWindowPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.DeclaredMethod(typeof(PixelWindow), "Show", Type.EmptyTypes) ??
            throw new MissingMethodException(typeof(PixelWindow).FullName, "Show()");
        yield return AccessTools.DeclaredMethod(typeof(PixelWindow), "Show",
            new[] { typeof(Vector2), typeof(Vector2), typeof(bool) }) ??
            throw new MissingMethodException(typeof(PixelWindow).FullName, "Show(Vector2, Vector2, bool)");
    }
    private static bool Prefix(PixelWindow __instance, ref PixelWindow __result)
    {
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) {  return true; }
        if (ui.InputLease.AllowShopWindow(__instance)) return true;
        __result = __instance;
        return false;
    }
}

// HasSelection includes unfinished native band/group gestures. Only Selected (3)
// survives clicks on our storage UI; native dragging still gets its release tail.
[HarmonyPatch(typeof(ItemMultiSelectHandler), "OnEventPress")]
internal static class WorkroomMultiSelectPressPatch
{
    private static bool Prefix(System.Collections.Generic.ISet<KeyCode> __0) {
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) {  return true; }
        return !ui.OwnsTextInput && !ui.IsolatesStoreRegion &&
        !ui.InputLease.OwnsMousePress(__0) && ui.UiState.AllowNativePress(__0);
    }
}

[HarmonyPatch(typeof(ItemMultiSelectHandler), "OnEventRelease")]
internal static class WorkroomMultiSelectReleasePatch
{
    private static bool Prefix(ItemMultiSelectHandler __instance) {
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) {  return true; }
        return (!ui.IsolatesStoreRegion || (int)__instance.Native().state is 1 or 2 or 4 or 5) &&
        !((int)__instance.Native().state == 3 && ui.OwnsPanelMouse);
    }
}

[HarmonyPatch(typeof(ItemMultiSelectHandler), "OnEventMouseMove")]
internal static class WorkroomMultiSelectMovePatch
{
    private static bool Prefix() {
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) {  return true; }
        return !ui.IsolatesStoreRegion;
    }
}

[HarmonyPatch(typeof(ItemMultiSelectHandler), "OnEventUpdate")]
internal static class WorkroomMultiSelectUpdatePatch
{
    private static bool Prefix(ItemMultiSelectHandler __instance) {
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) {  return true; }
        return !ui.IsolatesStoreRegion || (int)__instance.Native().state is 1 or 2 or 4 or 5;
    }
}

[HarmonyPatch(typeof(InputActionManager), "Update")]
internal static class WorkroomInputPatch
{
    private static bool Prefix() {
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) {  return true; }
        return !ui.BlocksSharedInput;
    }
}

// Update calls UpdateKeys for each handler before dispatching press/release.
// Suppress only new native presses while TMP owns text input. Keep key polling,
// released keys and native cleanup running, including the final key-up frame.
[HarmonyPatch(typeof(InputActionManager), "UpdateKeys", new[] { typeof(List<KeyCode>) })]
internal static class WorkroomStorageTextKeysPatch
{
    private static void Postfix(InputActionManager __instance)
    {
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) {  return; }
        if (ui.OwnsTextInput && __instance.Native().tempKeysPressed != null)
            __instance.Native().tempKeysPressed.As<System.Collections.Generic.ICollection<KeyCode>>().Clear();
    }
}

[HarmonyPatch(typeof(StoreUIManager), "Update")]
internal static class WorkroomStoreUiPatch
{
    private static bool Prefix() {
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) {  return true; }
        return !ui.BlocksNativeInput;
    }
}

[HarmonyPatch(typeof(EmporiumEntry), "Update")]
internal static class WorkroomStoreTickPatch
{
    private static bool Prefix() {
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) {  return true; }
        return !ui.BlocksNativeInput;
    }
}

[HarmonyPatch(typeof(ToolboxHelper), nameof(ToolboxHelper.HandleHotkeys))]
internal static class WorkroomToolPatch
{
    private static bool Prefix() {
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) {  return true; }
        return !ui.BlocksNativeInput && !ui.OwnsTextInput;
    }
}

[HarmonyPatch(typeof(WindowsHandler), "Update")]
internal static class WorkroomWindowsPatch
{
    private static bool Prefix() {
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) {  return true; }
        return !ui.BlocksSharedInput && !ui.OwnsTextInput;
    }
}

[HarmonyPatch(typeof(UIDragHandler))]
internal static class WorkroomDragPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        foreach (var name in new[] { "OnBeginDrag", "OnDrag", "OnPointerDown" })
            yield return AccessTools.DeclaredMethod(typeof(UIDragHandler), name) ??
                throw new MissingMethodException(typeof(UIDragHandler).FullName, name);
    }
    private static bool Prefix(UIDragHandler __instance, PointerEventData __0, MethodBase __originalMethod) {
        if (ShopEntryButton.IsEntry(__instance)) return __0.button == PointerEventData.InputButton.Left &&
            ShopEntryButton.AllowDrag(__instance, __originalMethod.Name);
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) {  return true; }
        return !ui.BlocksSharedInput &&
        ui.InputLease.AllowShopInteraction(__instance) &&
        (__originalMethod.Name == "OnDrag" || !ui.OwnsPanelMouse);
    }
}

[HarmonyPatch(typeof(LetterboxManager), "ConvertCanvases")]
internal static class WorkroomLetterboxPatch
{
    private static void Postfix() {
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) {  return; }
        ui.EnsureOverlay();
    }
}
