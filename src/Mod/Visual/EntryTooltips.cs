#nullable disable
using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine.UI;
using UnityEngine;
using UnityEngine.EventSystems;

namespace PCExpansion;

/// <summary>只处理本 Mod 入口提示；室内说明使用自有容器，店铺入口保留原生路径。</summary>
internal static class EntryTooltips
{
    internal sealed class Source
    {
        internal TooltipContainer Container;
        internal bool InRoom, Failed;
        internal RectTransform Bounds;
        internal GraphicRaycaster Raycaster;
        internal bool PointerInBounds() => Input.mousePresent && RectTransformUtility.RectangleContainsScreenPoint(
            Bounds, Input.mousePosition, Raycaster == null ? null : Raycaster.eventCamera);
    }
    private static readonly Dictionary<UiReference, Source> sources = new();
    private static long warnAt;
    private static bool roomCleanupPending;

    internal static Source Register(TooltipContainer source, bool inRoom, RectTransform bounds, GraphicRaycaster raycaster)
    {
        var binding = new Source { Container = source, InRoom = inRoom, Bounds = bounds, Raycaster = raycaster };
        sources.Add(source.ReferenceKey(), binding);
        return binding;
    }
    // Registration establishes ownership even when a native liveness probe fails.
    private static bool Owns(Component source) => !ReferenceEquals(source, null) && sources.ContainsKey(source.ReferenceKey());
    private static bool Active(Component source) => Owns(source) && OwnedUiCleanup.IsAlive(source) &&
        source.gameObject.activeInHierarchy && sources[source.ReferenceKey()].Container.Native().interactable != null &&
        sources[source.ReferenceKey()].Container.Native().interactable.isAvailable;
    private static bool InRoom(Component source) => Active(source) && sources[source.ReferenceKey()].InRoom;

    internal static bool AllowUpdate(TooltipContainer source)
    {
        if (!Owns(source)) return true;
        if (WorkroomDriver.Current?.Enabled != true) return false;
        var own = sources[source.ReferenceKey()];
        if (own.Failed || own.InRoom && roomCleanupPending) return false;
        try
        {
            if (!Active(source) || !own.PointerInBounds()) { Hide(source); return false; }
            var current = TooltipManager._instance;
            var hit = UiPointer.Target();
            if (!OwnedUiCleanup.IsAlive(source) || !source.gameObject.activeInHierarchy ||
                hit == null || hit.ReferenceKey() != source.gameObject.ReferenceKey())
            { Hide(source); return false; }
            if (InRoom(source)) { RoomTooltip.Show(source, current); return false; }
            if (!OwnedUiCleanup.IsAlive(current)) return false;
            // Native UpdateTooltip prefixes English "Unavailable" when isAvailable is temporarily false.
            // Keep the actual interaction guard; this exact-owner path only supplies the Chinese description.
            current.SetAndShowTooltip(source.content, source);
            return false;
        }
        catch (Exception ex) { Stop(own, ex); return false; }
    }

    internal static bool BeforeShow(TooltipManager current, Component nextOwner, out Source lease)
    {
        lease = Owns(nextOwner) ? sources[nextOwner.ReferenceKey()] : null;
        if (WorkroomDriver.Current?.Enabled != true) return lease == null;
        if (lease == null)
        {
            // A failed private tooltip must never block vanilla or other mods.
            if (!roomCleanupPending)
            {
                var previous = RoomTooltip.Owner;
                try { RoomTooltip.Hide(); }
                catch (Exception error)
                {
                    if (Owns(previous)) Stop(sources[previous.ReferenceKey()], error);
                    else { roomCleanupPending = true; Warn(error); }
                }
            }
            return true;
        }
        if (lease.Failed || lease.InRoom && roomCleanupPending) return false;
        try
        {
            if (!Active(nextOwner)) { Hide(nextOwner); return false; }
            if (lease.InRoom)
            {
                var source = lease.Container;
                var hit = lease.PointerInBounds() ? UiPointer.Target() : null;
                if (hit != null && hit.ReferenceKey() == source.gameObject.ReferenceKey()) RoomTooltip.Show(source, current);
                else Hide(source);
                return false;
            }
            if (!roomCleanupPending) RoomTooltip.Hide();
            return true;
        }
        catch (Exception error) { Stop(lease, error); return false; }
    }

    private static void HideNative(Component source)
    {
        var current = TooltipManager._instance;
        if (OwnedUiCleanup.IsAlive(current) && current.Native().tooltipOwner != null &&
            current.Native().tooltipOwner.ReferenceKey() == source.ReferenceKey()) current.HideTooltip();
    }

    internal static void Hide(Component source)
    {
        var cleanup = new OwnedUiCleanup();
        cleanup.Run("entry-tooltip.native-hide", () => HideNative(source));
        cleanup.Run("entry-tooltip.room-hide", () => RoomTooltip.Hide(source));
        cleanup.ThrowIfFailed();
    }

    private static void Stop(Source source, Exception error)
    {
        if (source.Failed) return;
        source.Failed = true;
        // The native callback captured this registration, not a later view/session.
        if (!sources.TryGetValue(source.Container.ReferenceKey(), out var current) || !ReferenceEquals(current, source)) return;
        var cleanup = new OwnedUiCleanup();
        cleanup.Run("entry-tooltip.native-stop", () => HideNative(source.Container));
        if (source.InRoom && ReferenceEquals(RoomTooltip.Owner, source.Container))
        {
            roomCleanupPending = true;
            cleanup.Run("entry-tooltip.room-stop", () => { RoomTooltip.Reset(); roomCleanupPending = false; });
        }
        cleanup.ThrowIfFailed();
        Warn(error);
    }

    internal static Exception NativeFailed(Source source, Exception error)
    {
        if (error == null || source == null) return error;
        Stop(source, error);
        return null;
    }

    internal static void Unregister(TooltipContainer source)
    {
        if (ReferenceEquals(source, null)) return;
        Hide(source);
        sources.Remove(source.ReferenceKey());
    }

    internal static void Update()
    {
        var sceneOwner = RoomTooltip.Owner;
        if (!ReferenceEquals(sceneOwner, null))
        {
            var own = Owns(sceneOwner) ? sources[sceneOwner.ReferenceKey()] : null;
            if (own != null && !own.Failed && !roomCleanupPending)
                try
                {
                    var hit = InRoom(sceneOwner) && own.PointerInBounds() ? UiPointer.Target() : null;
                    if (hit == null || hit.ReferenceKey() != sceneOwner.gameObject.ReferenceKey()) RoomTooltip.Hide();
                    else RoomTooltip.Move();
                }
                catch (Exception error) { Stop(own, error); }
        }
        var current = TooltipManager._instance;
        if (OwnedUiCleanup.IsAlive(current) && Owns(current.Native().tooltipOwner))
        {
            var owner = current.Native().tooltipOwner;
            var own = sources[owner.ReferenceKey()];
            if (!own.Failed)
                try
                {
                    var hit = Active(owner) && own.PointerInBounds() ? UiPointer.Target() : null;
                    if (hit == null || hit.ReferenceKey() != owner.gameObject.ReferenceKey()) Hide(owner);
                }
                catch (Exception error) { Stop(own, error); }
        }
    }

    internal static void Reset()
    {
        roomCleanupPending = true;
        var cleanup = new OwnedUiCleanup();
        cleanup.Run("entry-tooltip.native", () =>
        {
            var current = TooltipManager._instance;
            if (OwnedUiCleanup.IsAlive(current) && Owns(current.Native().tooltipOwner)) current.HideTooltip();
        });
        cleanup.Run("entry-tooltip.room", RoomTooltip.Reset);
        cleanup.ThrowIfFailed();
        roomCleanupPending = false;
    }

    // Called only by an explicit room entry/switch, after the previous resources retire.
    internal static void Reopen()
    {
        var failed = roomCleanupPending;
        foreach (var source in sources.Values) failed |= source.Failed;
        if (!failed) return;
        Reset();
        foreach (var source in sources.Values) source.Failed = false;
    }

    internal static void Warn(Exception ex)
    {
        if (NativeGameAccess.Clock < warnAt) return;
        warnAt = NativeGameAccess.Clock + 5000;
        Core.Log?.Warning("[工作间入口提示] " + ex);
    }

    /// <summary>Owned room-entry descriptions. Never reparent or restyle the shared native tooltip.</summary>
    private static class RoomTooltip
    {
        private static Canvas canvas;
        private static Image face;
        private static TextMeshProUGUI label;
        private static TooltipContainer owner;
        private static string content;
        private static int screenWidth, screenHeight;
        private static float scale, width, height;
        internal static TooltipContainer Owner => owner;

        internal static void Show(TooltipContainer source, TooltipManager native)
        {
            var changedOwner = ReferenceEquals(owner, null) || owner.ReferenceKey() != source.ReferenceKey();
            // Claim partially created resources too; a later source can replace
            // this claim during a native callback without old cleanup touching it.
            owner = source;
            Ensure();
            if (changedOwner && OwnedUiCleanup.IsAlive(native)) native.HideTooltip();
            var message = source.content ?? "";
            if (content != message || screenWidth != Screen.width || screenHeight != Screen.height) Layout(message);
            canvas.gameObject.SetActive(true);
            Move();
        }

        private static void Ensure()
        {
            if (OwnedUiCleanup.IsAlive(canvas)) return;
            canvas = UiElements.NewCanvas("PCExpansion.SceneEntryTooltip", 32690);
            canvas.GetComponent<GraphicRaycaster>().enabled = false;
            face = UiElements.Image(canvas.transform, "SceneDescription", OperationNotices.Background, false);
            label = UiElements.Text(face.transform, "Description", "", UiFonts.Require(("") + ("")), 15, true);
            label.fontSize = 15;
            label.alignment = TextAlignmentOptions.TopLeft;
            label.richText = false;
            label.enableWordWrapping = true;
            OperationNotices.Style(face.gameObject, label);
            // An empty first description must still get measured after recreation.
            content = null;
            screenWidth = screenHeight = -1;
        }

        private static void Layout(string message)
        {
            label.font = UiFonts.Require((message) + (message));
            label.fontSharedMaterial = label.font.material;
            label.enableAutoSizing = false;
            label.fontSize = 15;
            label.text = message;
            screenWidth = Screen.width; screenHeight = Screen.height;
            scale = Mathf.Min(screenWidth / 1280f, screenHeight / 720f);
            var maximumWidth = Mathf.Min(440, screenWidth / scale - 16);
            var preferred = label.GetPreferredValues(message, maximumWidth - 24, float.PositiveInfinity);
            width = Mathf.Clamp(preferred.x + 24, 100, maximumWidth);
            height = Mathf.Clamp(label.GetPreferredValues(message, width - 24, float.PositiveInfinity).y + 16,
                36, screenHeight / scale - 16);
            UiElements.Place(label.gameObject, 12, 8, width - 24, height - 16);
            label.fontSizeMin = 12; label.fontSizeMax = 15; label.enableAutoSizing = true;
            var rect = UiElements.Rect(face.gameObject);
            rect.anchorMin = rect.anchorMax = Vector2.zero;
            rect.pivot = new Vector2(0, 1);
            rect.sizeDelta = new Vector2(width, height);
            rect.localScale = new Vector3(scale, scale, 1);
            content = message;
        }

        // Called only while one owned description is visible, from the existing hover tail.
        internal static void Move()
        {
            if (ReferenceEquals(owner, null) || !OwnedUiCleanup.IsAlive(canvas)) return;
            if (screenWidth != Screen.width || screenHeight != Screen.height) Layout(content ?? "");
            var mouse = Input.mousePosition;
            var point = EntryPresentation.TooltipPosition(mouse.x, mouse.y, width * scale, height * scale, scale, Screen.width, Screen.height);
            UiElements.Rect(face.gameObject).anchoredPosition = new Vector2(point.X, point.Y);
        }

        internal static void Hide(Component source = null)
        {
            if (source != null && (ReferenceEquals(owner, null) || owner.ReferenceKey() != source.ReferenceKey())) return;
            try
            {
                if (OwnedUiCleanup.IsAlive(canvas)) canvas.gameObject.SetActive(false);
                owner = null;
            }
            catch { roomCleanupPending = true; throw; }
        }

        internal static void Reset()
        {
            var cleanup = new OwnedUiCleanup();
            cleanup.Run("room-tooltip.hide", () => Hide());
            cleanup.Run("room-tooltip.canvas", () =>
            {
                if (OwnedUiCleanup.IsAlive(canvas)) UiElements.Destroy(canvas);
                canvas = null; face = null; label = null; content = null; owner = null;
            });
            cleanup.ThrowIfFailed();
        }
    }


}

[HarmonyPatch(typeof(TooltipContainer), "UpdateTooltip", new Type[0])]
internal static class WorkroomEntryTooltipPatch
{
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static bool Prefix(TooltipContainer __instance) => EntryTooltips.AllowUpdate(__instance);
}

[HarmonyPatch(typeof(TooltipManager))]
internal static class WorkroomEntryTooltipShowPatch
{
    private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        foreach (var signature in new[] { new[] { typeof(string) }, new[] { typeof(string), typeof(Component) } })
            yield return AccessTools.DeclaredMethod(typeof(TooltipManager), "SetAndShowTooltip", signature) ??
                throw new MissingMethodException(typeof(TooltipManager).FullName, "SetAndShowTooltip");
    }
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static bool Prefix(TooltipManager __instance, object[] __args, out EntryTooltips.Source __state)
    {
        return EntryTooltips.BeforeShow(__instance, __args.Length > 1 ? __args[1] as Component : null, out __state);
    }

    [HarmonyFinalizer]
    private static Exception Finalizer(Exception __exception, EntryTooltips.Source __state) => EntryTooltips.NativeFailed(__state, __exception);
}
