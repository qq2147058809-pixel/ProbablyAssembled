using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PCExpansion;

/// <summary>独立悬停提示，复用原版信息内容，不搬移/显示/隐藏店铺的原版窗口。</summary>
internal sealed class WorkroomItemInfo : IDisposable
{
    private readonly WorkroomDriver owner;
    internal WorkroomItemInfo(WorkroomDriver owner) { this.owner = owner; }
    private const float BodySize = 19, EmphasisSize = 21, Padding = 12;
    private const float MinWidth = 240, NormalMaxWidth = 630, LongTextMaxWidth = 930;

    private readonly WorkroomItemInfoCache cache = new(WorkroomItemInformation.ReadNative, WorkroomItemInformation.FromSnapshot);
    private long epoch = -1, warnAt;
    private string? locale;
    private Canvas? canvas;
    private GameObject? face, background;
    private TextMeshProUGUI? label;
    private string? displayed;
    private string? formatSource, formattedText;
    private Vector2 screen;
    private bool faulted;

    internal void Update(WorkroomStorageState.Record? record)
    {
        if (faulted) return;
        var stage = "快照信息";
        try
        {
            if (record == null || !owner.Storage.State.Ready || owner.Storage.Busy) { Clear(); return; }
            if (epoch != owner.Storage.State.Epoch || locale != LanguageText.LocaleCode)
            {
                cache.Clear(); epoch = owner.Storage.State.Epoch; locale = LanguageText.LocaleCode;
            }
            var content = cache.Get(record.Id, record.Item, NativeGameAccess.Clock, !owner.Storage.CandidateCleanupPending, out var error);
            if (error != null) Warn("原版内容", record.Item.Identifier, error);
            stage = "悬停框绘制";
            var infoKey = ItemTooltipHandler.current?.key ?? KeyCode.LeftAlt;
            var text = Input.GetKey(infoKey) ? content.Advanced : content.Basic;
            var compatible = owner.UiState.Highlight.Description(record.Item);
            if (compatible.Length > 0) text += "\n" + compatible;
            Draw(text, content.Characters + compatible);
        }
        catch (Exception ex)
        {
            faulted = true;
            try { Clear(); }
            catch (Exception cleanup) { ex = new AggregateException("物品提示已停用，原视图仍待清理。", ex, cleanup); }
            Warn(stage, record?.Item.Identifier ?? "", ex);
        }
    }

    private void Build(string characters)
    {
        var font = UiFonts.Require((characters) + (characters));
        canvas = UiElements.NewCanvas("PCExpansion.WorkroomItemInfo", 32680);
        try
        {
            canvas.GetComponent<GraphicRaycaster>().enabled = false;
            face = UiElements.Image(canvas.transform, "TooltipBorder", new Color(.53f,.29f,.25f,1), false).gameObject;
            UiSurfaceAssets.Fill(face.GetComponent<Image>());
            face.SetActive(false);
            background = UiElements.Image(face.transform, "TooltipBackground", new Color(.16f,.13f,.20f,1), false).gameObject;
            UiSurfaceAssets.Fill(background.GetComponent<Image>(), RenderingGeometry.ControlRadius - 2);
            label = UiElements.Text(face.transform, "ItemInformation", "", font, BodySize, true);
            label.fontSize = BodySize;
            label.fontStyle = FontStyles.Normal;
            label.richText = true; label.enableWordWrapping = true;
            label.alignment = TextAlignmentOptions.TopLeft;
            label.color = new Color(.77f,.77f,.69f,1);
            label.overflowMode = TextOverflowModes.Ellipsis;
            displayed = null;
            EnsureOverlay();
        }
        catch
        {
            UiElements.Destroy(canvas);
            canvas = null; face = background = null; label = null; displayed = null;
            throw;
        }
    }

    private void Draw(string text, string characters)
    {
        if (string.IsNullOrWhiteSpace(text)) { Clear(); return; }
        if (!string.Equals(text, formatSource, StringComparison.Ordinal))
        {
            formatSource = text;
            formattedText = FormatText(text);
        }
        var formatted = formattedText!;
        if (!UiElements.Alive(canvas) || !UiElements.Alive(label))
        {
            if (UiElements.Alive(canvas))
            {
                WorkroomNativeContext.ForgetLetterboxCanvases(canvas!, null!, null!);
                UiElements.Destroy(canvas!);
            }
            Build(characters);
        }
        // Item information uses a 1920x1080 reference scale, independently
        // of the workroom's 1280x720 interaction layout.
        var scale = Mathf.Min(Screen.width/1920f, Screen.height/1080f);
        var currentScreen = new Vector2(Screen.width, Screen.height);
        var rect = UiElements.Rect(face!);
        var refresh = displayed != formatted || screen != currentScreen || !face!.activeSelf;
        if (refresh)
        {
            var font = UiFonts.Require((characters) + (characters));
            label!.font = font; label.fontSharedMaterial = font.material;
            label.text = formatted;
            face!.SetActive(true);
            label.ForceMeshUpdate(false, true);
            var maxWidth = Mathf.Min(LongTextMaxWidth, (Screen.width-16)/scale);
            var maxHeight = (Screen.height-16)/scale;
            var natural = label.GetPreferredValues(formatted, maxWidth-Padding*2, float.PositiveInfinity);
            var naturalWidth = float.IsFinite(natural.x) && natural.x > 0 ? natural.x+Padding*2 : MinWidth;
            var width = Mathf.Clamp(naturalWidth, Mathf.Min(MinWidth, maxWidth),
                Mathf.Min(NormalMaxWidth, maxWidth));
            var preferred = label.GetPreferredValues(formatted, width-Padding*2, float.PositiveInfinity);
            if (preferred.y > 0 && preferred.y+Padding*2 > maxHeight && width < maxWidth)
            {
                var widest = label.GetPreferredValues(formatted, maxWidth-Padding*2, float.PositiveInfinity);
                if (widest.y > 0 && widest.y+Padding*2 <= maxHeight)
                {
                    var low = width; var high = maxWidth;
                    for (var i = 0; i < 6; i++)
                    {
                        var middle = (low+high)*.5f;
                        var measured = label.GetPreferredValues(formatted, middle-Padding*2, float.PositiveInfinity);
                        if (measured.y+Padding*2 <= maxHeight) high = middle;
                        else low = middle;
                    }
                    width = high;
                    preferred = label.GetPreferredValues(formatted, width-Padding*2, float.PositiveInfinity);
                }
                else if (widest.y > 0 && widest.y < preferred.y)
                {
                    width = maxWidth;
                    preferred = widest;
                }
            }
            // The text was measured at its final font size. Add padding once.
            // Retry next frame if the dynamic atlas transiently reports no height.
            var validHeight = float.IsFinite(preferred.y) && preferred.y > 0;
            var textHeight = validHeight ? preferred.y : BodySize*2;
            var height = Mathf.Min(Mathf.Max(textHeight+Padding*2, EmphasisSize*1.5f+Padding*2), maxHeight);
            UiElements.Place(face!, 0, 0, width, height);
            UiElements.Place(background!, 2, 2, width-4, height-4);
            UiElements.Place(label.gameObject, Padding, Padding,
                width-Padding*2, height-Padding*2);
            rect.localScale = new Vector3(scale,scale,1);
            displayed = validHeight ? formatted : null;
            screen = currentScreen;
        }
        var mouse = (Vector2)Input.mousePosition;
        var w = rect.rect.width*scale; var h = rect.rect.height*scale;
        var x = mouse.x+16*scale;
        if (x+w > Screen.width-8) x = mouse.x-w-16*scale;
        x = Mathf.Clamp(x, 8, Screen.width-w-8);
        var top = Mathf.Clamp(mouse.y-12*scale, h+8, Screen.height-8);
        rect.anchoredPosition = new Vector2(x, top-Screen.height);
        face!.SetActive(true);
        // Rebuild after activation; a previously hidden TMP mesh otherwise can
        // leave the border visible while its text has not been regenerated.
        if (refresh) label!.ForceMeshUpdate(false, true);
    }

    private static string FormatText(string text)
    {
        var compact = Regex.Replace(text.Replace("\r\n", "\n").Replace('\r', '\n'),
            @"(?:[ \t]*\n){3,}", "\n\n").Trim('\n');
        var lines = compact.Split('\n');
        var first = true;
        for (var i = 0; i < lines.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i])) continue;
            if (first)
            {
                lines[i] = "<size=" + EmphasisSize + "><b>" + lines[i] + "</b></size>";
                first = false;
            }
            else if (lines[i].Contains("<b>", StringComparison.OrdinalIgnoreCase) || WarningColor(lines[i]))
                lines[i] = "<size=" + EmphasisSize + "><b>" + lines[i] + "</b></size>";
        }
        return string.Join("\n", lines);
    }

    private static bool WarningColor(string line)
    {
        // Native warning headers use red/orange text. Leave mixed category
        // lists at body size even when one tag in the list is red.
        if (line.Contains('[') || line.Contains('［')) return false;
        foreach (Match match in Regex.Matches(line, @"<color\s*=\s*#([0-9a-fA-F]{6})>", RegexOptions.IgnoreCase))
        {
            var hex = match.Groups[1].Value;
            var red = Convert.ToInt32(hex.Substring(0, 2), 16);
            var green = Convert.ToInt32(hex.Substring(2, 2), 16);
            var blue = Convert.ToInt32(hex.Substring(4, 2), 16);
            if (red >= 150 && red > green*1.2f && red > blue*1.1f) return true;
        }
        return false;
    }

    private void Warn(string stage, string identifier, Exception ex)
    {
        if (NativeGameAccess.Clock < warnAt) return;
        warnAt = NativeGameAccess.Clock + 10000;
        Core.Log?.Warning($"[工作间物品提示] stage={stage}，item={identifier}：{ex}");
    }
    internal void Clear()
    {
        OwnedUiCleanup.Deactivate(face);
        displayed = null;
    }
    // Hover loss, dragging and cache invalidation only hide. A real window/room
    // opening is the sole recovery boundary for this view's failed display/read.
    internal void Reopen()
    {
        if (faulted) Dispose();
        cache.Reopen();
        faulted = false;
    }
    internal void EnsureOverlay(LetterboxCanvasBatch? batch = null)
    {
        LetterboxCanvasBatch.CollectOrForget(batch, canvas);
        WorkroomView.Overlay(canvas!);
    }
    public void Dispose()
    {
        cache.Clear(); epoch = -1; locale = null; displayed = null; screen = Vector2.zero;
        var cleanup = new OwnedUiCleanup();
        cleanup.Run("item_info.stop", () => OwnedUiCleanup.DeactivateCanvas(canvas));
        cleanup.Run("item_info.canvas", () =>
        {
            if (!ReferenceEquals(canvas, null))
            {
                WorkroomNativeContext.ForgetLetterboxCanvases(canvas!, null!, null!);
                UiElements.Destroy(canvas!);
            }
            canvas = null; face = background = null; label = null;
        });
        cleanup.ThrowIfFailed();
    }
}

/// <summary>Per-view tooltip text; native failures stay stopped until an explicit reopen.</summary>
internal sealed class WorkroomItemInfoCache
{
    private sealed class Entry
    {
        internal WorkroomItemCodec.Snapshot Snapshot = null!;
        internal ItemInformationPresentation.Content? Content;
        internal long Count, Value, LastUsed;
        internal int Orientation;
        internal bool Broken, Flipped, NativeReady;
        internal bool Matches(WorkroomItemCodec.Snapshot item) => ReferenceEquals(Snapshot, item) &&
            Count == item.Count && Value == item.Value && Broken == item.Broken &&
            Orientation == item.Orientation && Flipped == item.Flipped;
    }

    private readonly Dictionary<string, Entry> entries = new(StringComparer.Ordinal);
    private bool nativeFailed;
    private readonly Func<WorkroomItemCodec.Snapshot, ItemInformationPresentation.Content> native, fallback;
    internal WorkroomItemInfoCache(Func<WorkroomItemCodec.Snapshot, ItemInformationPresentation.Content> native,
        Func<WorkroomItemCodec.Snapshot, ItemInformationPresentation.Content> fallback)
    { this.native = native; this.fallback = fallback; }
    internal void Clear() => entries.Clear();
    internal void Reopen()
    {
        if (!nativeFailed) return;
        Clear(); nativeFailed = false;
    }

    internal ItemInformationPresentation.Content Get(string id, WorkroomItemCodec.Snapshot item,
        long now, bool allowNative, out Exception? error)
    {
        error = null;
        if (!entries.TryGetValue(id, out var saved) || !saved.Matches(item))
        {
            saved = new Entry { Snapshot = item, Count = item.Count, Value = item.Value,
                Broken = item.Broken, Orientation = item.Orientation, Flipped = item.Flipped };
            if (!entries.ContainsKey(id) && entries.Count >= 32)
            {
                string? oldest = null; var lastUsed = long.MaxValue;
                foreach (var pair in entries)
                    if (pair.Value.LastUsed < lastUsed) { oldest = pair.Key; lastUsed = pair.Value.LastUsed; }
                if (oldest != null) entries.Remove(oldest);
            }
            entries[id] = saved;
        }
        saved.LastUsed = now;
        if (!saved.NativeReady && !nativeFailed && allowNative)
        {
            try { saved.Content = native(item); saved.NativeReady = true; }
            catch (Exception ex) { nativeFailed = true; error = ex; }
        }
        // Native text is the requested result. Parse snapshot descriptions only
        // when restore/cleanup failed or restoration is temporarily unavailable.
        return saved.Content ??= fallback(item);
    }
}
