using System;
using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PCExpansion;

/// <summary>Shared notice skin and one explicitly owned fallback notice with a bounded expiry.</summary>
internal static class OperationNotices
{
    internal static readonly Color Background = new(.18f, .24f, .20f, 1);
    internal static readonly Color Ink = new(.93f, .92f, .81f, 1);
    internal static readonly Color Edge = new(.88f, .78f, .47f, 1);

    private sealed class Fallback
    {
        internal Canvas? Canvas;
        internal readonly IModCoroutines Scheduler;
        internal object? Expiry;
        internal long Generation;
        internal Fallback(IModCoroutines scheduler) { Scheduler = scheduler; }
    }
    private static Fallback? fallback;

    // Formatting, quantity reads and display share one post-commit boundary.
    // A feedback failure never changes the already recorded item/cash outcome.
    internal static void Feedback(Action action)
    {
        try { action(); }
        catch (Exception error) { Core.Log?.Warning("操作提示未显示，已完成的业务结果保留：" + error); }
    }

    internal static void Style(GameObject root, TextMeshProUGUI text)
    {
        var face = root.GetComponent<Image>();
        face.color = Background;
        face.raycastTarget = false;
        UiSurfaceAssets.Fill(face, RenderingGeometry.WindowRadius);
        var border = UiElements.Image(root.transform, "OperationNoticeBorder", Edge, false);
        UiSurfaceAssets.Outline(border, RenderingGeometry.WindowRadius);
        UiElements.Stretch(border.gameObject);
        text.color = Ink;
        text.raycastTarget = false;
    }

    internal static void Show(string message, bool allowNativeFallback = true)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        try { Release(); }
        catch (Exception cleanupFailure)
        {
            // The old canvas/token is still owned. Do not replace it with a new fallback.
            ReportFailure(message, allowNativeFallback, cleanupFailure);
            return;
        }
        try
        {
            if (WorkroomDriver.Current?.TryNotifyOperation(message) == true) return;
            ShowFallback(message);
        }
        catch (Exception creationFailure)
        {
            Release();
            ReportFailure(message, allowNativeFallback, creationFailure);
        }
    }

    private static void ReportFailure(string message, bool allowNativeFallback, Exception failure)
    {
        Core.Debug("操作提示显示失败：" + failure.Message);
        if (!allowNativeFallback) return;
        // Preserve the message if custom UI is unavailable during loading.
        try { StoreUIManager.Instance?.Notify(message, "default"); }
        catch (Exception native) { Core.Debug("操作提示原生显示失败：" + native.Message); }
    }

    private static void ShowFallback(string message)
    {
        // Capture the scheduler that creates this exact token; a later host cannot stop it.
        var owner = new Fallback(ModRuntime.Coroutines);
        fallback = owner;
        var canvas = owner.Canvas = UiElements.NewCanvas("PCExpansion.OperationNotice", 32690);
        var font = UiFonts.Require((message) + (message));
        var face = UiElements.Image(canvas.transform, "OperationNotice", Background, false);
        var text = UiElements.Text(face.transform, "Message", message, font, 15);
        text.richText = false;
        text.enableWordWrapping = true;
        text.enableAutoSizing = false;
        text.fontSize = 15;
        var height = Mathf.Clamp(text.GetPreferredValues(message, 868, float.PositiveInfinity).y + 20, 48, 300);
        var scale = Mathf.Min(Screen.width / 1280f, Screen.height / 720f);
        var rect = UiElements.Rect(face.gameObject);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, 1);
        rect.anchoredPosition = new Vector2(0, -18 * scale);
        rect.sizeDelta = new Vector2(900, height);
        rect.localScale = new Vector3(scale, scale, 1);
        UiElements.Place(text.gameObject, 16, 10, 868, height - 20);
        text.fontSizeMin = 12; text.fontSizeMax = 15; text.enableAutoSizing = true;
        Style(face.gameObject, text);
        var current = owner.Generation;
        owner.Expiry = owner.Scheduler.Start(Expire(owner, current,
            Math.Max(5000, Math.Min(15000, 3000 + message.Length * 65)) / 1000f));
    }

    private static IEnumerator Expire(Fallback owner, long current, float seconds)
    {
        yield return owner.Scheduler.WaitRealtime(seconds);
        // A failed Stop can leave this iterator alive. It no longer owns any cleanup.
        if (!ReferenceEquals(fallback, owner) || current != owner.Generation) yield break;
        owner.Expiry = null; // This exact expiry has naturally completed.
        try
        {
            DestroyCanvas(owner);
            if (ReferenceEquals(fallback, owner)) fallback = null;
        }
        catch (Exception failure)
        {
            // Keep the original canvas reachable for explicit Release, even after natural expiry.
            Core.Debug("操作提示到期清理：" + failure.Message);
        }
    }

    internal static void Release()
    {
        var owner = fallback;
        if (owner == null) return;
        owner.Generation++;
        var cleanup = new OwnedUiCleanup();
        cleanup.Run("notice.expiry", () =>
        {
            if (owner.Expiry == null) return;
            owner.Scheduler.Stop(owner.Expiry);
            owner.Expiry = null;
        });
        cleanup.Run("notice.canvas", () => DestroyCanvas(owner));
        cleanup.ThrowIfFailed();
        if (ReferenceEquals(fallback, owner)) fallback = null;
    }

    private static void DestroyCanvas(Fallback owner)
    {
        // Strict probes and native failures retain the exact resource, unlike display-only Alive.
        if (OwnedUiCleanup.IsAlive(owner.Canvas)) UnityEngine.Object.Destroy(owner.Canvas!.gameObject);
        owner.Canvas = null;
    }
}
