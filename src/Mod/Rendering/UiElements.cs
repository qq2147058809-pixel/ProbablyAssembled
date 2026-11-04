#nullable disable
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace PCExpansion;

/// <summary>Mod界面的UGUI节点构造及按Canvas归属的悬停记录。</summary>
internal static class UiElements
{
    private sealed class Hover
    {
        internal Canvas Owner;
        internal RectTransform Rect;
        internal Image Image;
        internal Color Color;
    }
    private sealed class HoverGroup
    {
        internal Canvas Owner;
        internal WorkroomUiContext Context;
        internal readonly List<Hover> Items = new();
    }
    private static readonly List<HoverGroup> hovers = new();

    internal static bool Alive(UnityEngine.Object value)
    {
        try { return !ReferenceEquals(value, null) && NativeGameAccess.IsAlive(value); }
        catch { return false; }
    }

    internal static T Add<T>(GameObject go) where T : Component
    {
        return go.AddComponent<T>() ?? throw new InvalidOperationException("工作间界面组件未就绪：" + typeof(T).Name);
    }

    internal static GameObject New(string name, Transform parent)
    {
        var go = new GameObject(name);
        try { Add<RectTransform>(go).SetParent(parent, false); return go; }
        catch { UnityEngine.Object.Destroy(go); throw; }
    }

    internal static RectTransform Rect(GameObject go) => go.transform.As<RectTransform>();

    internal static Canvas NewCanvas(string name, int order)
    {
        var go = New(name, null);
        try
        {
            var canvas = Add<Canvas>(go);
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = order;
            canvas.overrideSorting = true;
            var scaler = Add<CanvasScaler>(go);
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = 1f;
            scaler.referencePixelsPerUnit = 100f;
            Add<GraphicRaycaster>(go);
            return canvas;
        }
        catch { UnityEngine.Object.Destroy(go); throw; }
    }

    internal static void Stretch(GameObject go)
    {
        var rect = Rect(go);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    internal static void Place(GameObject go, float x, float y, float w, float h)
    {
        var rect = Rect(go);
        rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
        rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(w, h);
    }

    internal static Image Image(Transform parent, string name, Color color, bool raycast)
    {
        var image = Add<Image>(New(name, parent));
        image.color = color;
        image.raycastTarget = raycast;
        return image;
    }

    internal static TextMeshProUGUI Text(Transform parent, string name, string text,
        TMP_FontAsset font, float size, bool left = false)
    {
        var label = Add<TextMeshProUGUI>(New(name, parent));
        label.font = font;
        label.fontSharedMaterial = font.material;
        label.text = text;
        var originalAssemblyFont = UsesOriginalAssemblyFont(parent);
        label.fontSize = originalAssemblyFont ? size : size * 1.25f;
        label.fontStyle = originalAssemblyFont ? FontStyles.Normal : FontStyles.Bold;
        label.enableAutoSizing = false;
        label.enableWordWrapping = false;
        label.richText = false;
        label.raycastTarget = false;
        label.color = new Color(.96f, .98f, 1, 1);
        label.alignment = (TextAlignmentOptions)(left ? 513 : 514);
        return label;
    }

    // The 1.1 text enlargement applies to other workroom windows. These assembly,
    // processing and repair windows use their original font metrics so fixed slot
    // labels and descriptions remain inside their existing rectangles.
    internal static bool UsesOriginalAssemblyFont(Transform parent)
    {
        for (var current = parent; current != null; current = current.parent)
        {
            var name = current.name;
            if (name == "ProcessingEntry" || name == "BoardEntry" ||
                name.StartsWith("Assembly_", StringComparison.Ordinal) ||
                name.StartsWith("MachineAssembly_", StringComparison.Ordinal) ||
                name.StartsWith("MachineRepair_", StringComparison.Ordinal)) return true;
            if (name == "PanelReference") break;
        }
        return false;
    }

    // A drawn key can use the same event/hover ownership without a text label.
    internal static GameObject Button(Canvas owner, Transform parent, string name, Color color, Action click)
    {
        var context = owner.GetComponent<WorkroomUiOwner>()?.Context;
        var image = Image(parent, name, color, true);
        var button = Add<Button>(image.gameObject);
        button.targetGraphic = image;
        button.transition = Selectable.Transition.None;
        button.onClick.AddListener(NativeGameAccess.Action((Action)(() =>
        {
            if (context == null || context.Owner.UiState.AllowsControl(context, image.gameObject)) click();
        })));
        var group = hovers.Find(group => Alive(group.Owner) && group.Owner.ReferenceKey() == owner.ReferenceKey());
        if (group == null) { group = new HoverGroup { Owner = owner, Context = context }; hovers.Add(group); }
        group.Items.Add(new Hover { Owner = owner, Rect = Rect(image.gameObject), Image = image, Color = color });
        return image.gameObject;
    }

    internal static void Forget(Canvas owner)
    {
        for (var i = hovers.Count - 1; i >= 0; i--)
            if (!Alive(hovers[i].Owner) || !ReferenceEquals(owner, null) && hovers[i].Owner.ReferenceKey() == owner.ReferenceKey()) hovers.RemoveAt(i);
    }

    internal static void UpdateHover()
    {
        GameObject target = null;
        var targetRead = false;
        for (var i = hovers.Count - 1; i >= 0; i--)
        {
            var group = hovers[i];
            if (!Alive(group.Owner))
            { hovers.RemoveAt(i); continue; }
            if (!group.Owner.isActiveAndEnabled || !group.Owner.gameObject.activeInHierarchy) continue;
            for (var j = group.Items.Count - 1; j >= 0; j--)
            {
                var hover = group.Items[j];
                if (!Alive(hover.Rect) || !Alive(hover.Image)) { group.Items.RemoveAt(j); continue; }
                if (!hover.Rect.gameObject.activeInHierarchy) continue;
                var on = Input.mousePresent && (group.Context == null ||
                    group.Context.Owner.UiState.AllowsControl(group.Context, hover.Rect.gameObject)) &&
                    RectTransformUtility.RectangleContainsScreenPoint(hover.Rect, Input.mousePosition, null);
                if (on)
                {
                    if (!targetRead) { target = UiPointer.Target(); targetRead = true; }
                    on = target != null && (target.ReferenceKey() == hover.Rect.gameObject.ReferenceKey() || target.transform.IsChildOf(hover.Rect));
                }
                var c = hover.Color;
                var color = on ? new Color(c.r + (1-c.r)*.22f, c.g + (1-c.g)*.22f,
                    c.b + (1-c.b)*.22f, c.a) : c;
                if (hover.Image.color != color) hover.Image.color = color;
            }
        }
    }

    internal static void Destroy(Canvas canvas)
    {
        if (ReferenceEquals(canvas, null)) return;
        Forget(canvas);
        if (!OwnedUiCleanup.IsAlive(canvas)) return;
        var root = canvas.gameObject;
        if (!OwnedUiCleanup.IsAlive(root)) return;
        root.SetActive(false);
        UnityEngine.Object.Destroy(root);
    }
}
