#nullable disable
using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace PCExpansion;

/// <summary>仅工作间13个子窗使用的场景和金属按钮；不登记到全局调试悬停表。</summary>
internal static class WorkroomPanelSkin
{
    internal enum SkinStyle { Secondary, Primary, Ghost, Danger }
    internal enum TagKind { Ok, Bad, Hot, Pending }
    internal const float Width = 720, Height = 424, SceneX = 176, SceneY = 38;
    internal const float PreviewWidth = 306, PreviewHeight = 250;
    private sealed class Binding
    {
        internal Canvas Owner;
        internal WorkroomUiContext Context;
        internal GameObject Root, Window;
        internal Button Button;
        internal Image Face;
        internal Image[] Edges;
        internal TextMeshProUGUI Label;
        internal bool Slot, Selected, Museum, Card;
        internal int StyleRadius;
        internal SkinStyle Style;
        internal int State = -1;
    }
    private static readonly Dictionary<UiReference, Binding> bindings = new();
    private sealed class WindowButtons
    {
        internal GameObject Root;
        internal readonly List<Binding> Buttons = new();
        internal readonly List<WindowButtons> Children = new();

        internal WindowButtons GetOrAddBranch(Transform parent)
        {
            var root = parent.gameObject;
            if (ReferenceEquals(root, Root)) return this;
            var ancestor = GetOrAddBranch(parent.parent);
            foreach (var child in ancestor.Children)
                if (ReferenceEquals(child.Root, root)) return child;
            var branch = new WindowButtons { Root = root };
            ancestor.Children.Add(branch);
            return branch;
        }
    }
    private static readonly Dictionary<UiReference, List<WindowButtons>> byCanvas = new();
    private static Binding pressed;
    internal static readonly Color Ink = new(.933f,.918f,.867f,1), Gold = new(.878f,.780f,.471f,1),
        Teal = new(.561f,.780f,.639f,1), Rust = new(.878f,.627f,.486f,1),
        Field = new(.086f,.125f,.110f,1), Paper = new(.141f,.192f,.169f,1);
    internal static string Text(string key, params object[] args) => LanguageText.Get("workroom.polish." + key, args);
    internal static string FontText => Text("object") + Text("materials") + Text("cost") + Text("result") +
        Text("tips") + Text("status") + Text("summary") + Text("none") + Text("required_owned", 0, 0) +
        Text("cash", 0, 0) + Text("open_slots", 0) + Text("unit_value", 0) + Text("notes") + Text("no_candidates") +
        Text("component_summary", 0, 0, 0, 0) + Text("discard_warning");
    internal static string Escape(string value)
    {
        var result = new StringBuilder();
        foreach (var character in value ?? "")
            result.Append(character == '<' ? "<noparse><</noparse>" : character == '>' ? "<noparse>></noparse>" : character.ToString());
        return result.ToString();
    }
    internal static void Label(TextMeshProUGUI label, float size, float alpha = 1, bool bold = false)
    {
        label.fontSize = size; label.enableAutoSizing = false;
        label.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
        label.color = new Color(Ink.r, Ink.g, Ink.b, alpha);
    }
    // Explicit opt-in: legacy callers and the first-round Secondary branch are unchanged.
    internal static void Style(GameObject root, SkinStyle style, bool pill = false, int? explicitRadius = null)
    {
        if (!bindings.TryGetValue(root.ReferenceKey(), out var binding) || binding.Slot || binding.Museum) return;
        var radius = explicitRadius ?? (pill ? Math.Min(16, (int)(UiElements.Rect(root).rect.height / 2)) : 6);
        if (binding.Style == style && binding.StyleRadius == radius) return;
        binding.Style = style; binding.StyleRadius = radius;
        UiSurfaceAssets.Fill(binding.Face, radius);
        foreach (var edge in binding.Edges) UiSurfaceAssets.Outline(edge, radius);
        if (binding.Label != null) { binding.Label.enableAutoSizing = false; binding.Label.fontStyle = FontStyles.Normal; }
        var state = binding.State; binding.State = -1; Paint(binding, state);
    }
    internal static void Card(GameObject root)
    {
        if (!bindings.TryGetValue(root.ReferenceKey(), out var binding)) return;
        binding.Card = true; var state = binding.State; binding.State = -1; Paint(binding, state);
    }
    internal static void Opacity(GameObject root, float alpha)
    {
        var group = root.GetComponent<CanvasGroup>();
        if (group == null) group = UiElements.Add<CanvasGroup>(root);
        if (group.alpha != alpha) group.alpha = alpha;
    }
    internal static GameObject Surface(GameObject parent, string name, float x, float y, float width, float height, bool field = false)
    {
        var panel = Panel(parent, name, x, y, width, height, field ? Field : Paper, 6);
        foreach (var edge in panel.GetComponentsInChildren<Image>())
            if (edge.gameObject.ReferenceKey() != panel.ReferenceKey()) edge.color = new Color(.639f,.655f,.561f,.2f);
        return panel;
    }
    private static GameObject Window(Transform parent)
    {
        while (parent.parent != null && parent.parent.name != "PanelReference") parent = parent.parent;
        return parent.gameObject;
    }
    internal static GameObject Button(Canvas owner, Transform parent, string name, string text,
        TMP_FontAsset font, float size, Action click, bool slot = false, bool museum = false, bool playClickSound = true,
        SkinStyle style = SkinStyle.Secondary)
    {
        var context = owner.GetComponent<WorkroomUiOwner>()?.Context ??
            throw new InvalidOperationException("工作间按钮缺少创建时的界面拥有者。");
        var radius = style == SkinStyle.Secondary ? RenderingGeometry.ControlRadius : 6;
        var face = UiElements.Image(parent, name, Color.white, true);
        if (!slot && !museum) UiSurfaceAssets.Fill(face, radius);
        var button = UiElements.Add<Button>(face.gameObject);
        button.targetGraphic = face;
        button.transition = Selectable.Transition.None;
        button.onClick.AddListener(NativeGameAccess.Action(context.Bind(() =>
        {
            if (context.Owner.AudioSettings.BlocksInput || !context.Owner.UiState.AllowsButton(context, face.gameObject)) return;
            click();
            if (playClickSound && !slot && name is "Close" or "Previous" or "Next" or "WorkbenchProcessing" or "WorkbenchAssembly") context.Owner.RoomAudio.Play("ui");
        })));
        var binding = new Binding { Owner = owner, Context = context, Root = face.gameObject, Window = Window(parent),
            Button = button, Face = face, Slot = slot, Museum = museum, Style = style,
            Edges = Frame(face.gameObject, new Color(.65f,.67f,.58f,1), slot || museum ? 0 : radius) };
        if (!slot)
        {
            binding.Label = UiElements.Text(face.transform, "Label", text, font, size);
            UiElements.Stretch(binding.Label.gameObject);
            if (!UiElements.UsesOriginalAssemblyFont(parent))
            {
                binding.Label.enableAutoSizing = true;
                binding.Label.fontSizeMin = size;
                binding.Label.fontSizeMax = size * 1.25f;
            }
            binding.Label.overflowMode = TextOverflowModes.Ellipsis;
        }
        bindings[face.gameObject.ReferenceKey()] = binding;
        if (!byCanvas.TryGetValue(owner.ReferenceKey(), out var windows))
            byCanvas.Add(owner.ReferenceKey(), windows = new List<WindowButtons>());
        var group = windows.Find(window => ReferenceEquals(window.Root, binding.Window));
        if (group == null) windows.Add(group = new WindowButtons { Root = binding.Window });
        group.GetOrAddBranch(parent).Buttons.Add(binding);
        Paint(binding, 0);
        return face.gameObject;
    }
    internal static void Selected(GameObject root, bool selected)
    {
        if (bindings.TryGetValue(root.ReferenceKey(), out var binding)) binding.Selected = selected;
    }
    internal static GameObject Tag(Transform parent, string name, string text, TMP_FontAsset font, TagKind kind)
    {
        var face = UiElements.Image(parent, name, Color.white, false);
        UiSurfaceAssets.Fill(face, 10);
        var label = UiElements.Text(face.transform, "Label", text, font, 10.5f);
        label.fontSize = 10.5f; label.fontStyle = FontStyles.Normal;
        label.enableAutoSizing = false; label.alignment = TextAlignmentOptions.Center;
        UiElements.Stretch(label.gameObject);
        var rect = UiElements.Rect(label.gameObject);
        rect.offsetMin = new Vector2(8, 0); rect.offsetMax = new Vector2(-8, 0);
        SetTag(face.gameObject, text, kind);
        return face.gameObject;
    }
    internal static void SetTag(GameObject root, string text, TagKind kind)
    {
        var ink = kind switch { TagKind.Ok => new Color(.561f,.780f,.639f,1),
            TagKind.Bad => new Color(.878f,.627f,.486f,1), TagKind.Hot => new Color(.765f,.627f,.878f,1),
            _ => new Color(.933f,.918f,.867f,.5f) };
        var face = kind == TagKind.Pending ? new Color(.165f,.220f,.192f,1) :
            new Color(ink.r, ink.g, ink.b, kind == TagKind.Bad ? .13f : .12f);
        root.GetComponent<Image>().color = face;
        var label = root.transform.Find("Label").GetComponent<TextMeshProUGUI>();
        label.text = text; label.color = ink;
    }
    private static Image[] Frame(GameObject root, Color color, int radius = RenderingGeometry.ControlRadius)
    {
        if (radius > 0)
        {
            var outline = UiElements.Image(root.transform, "RoundedFrame", color, false);
            UiSurfaceAssets.Outline(outline, radius);
            UiElements.Stretch(outline.gameObject);
            return new[] { outline };
        }
        var result = new Image[4];
        for (var i = 0; i < 4; i++)
        {
            result[i] = UiElements.Image(root.transform, "Edge"+i, color, false);
            var rect = UiElements.Rect(result[i].gameObject);
            rect.anchorMin = i == 1 ? new Vector2(1,0) : i == 3 ? new Vector2(0,1) : Vector2.zero;
            rect.anchorMax = i == 0 ? new Vector2(0,1) : i == 2 ? new Vector2(1,0) : Vector2.one;
            rect.offsetMin = i == 1 ? new Vector2(-1,0) : i == 3 ? new Vector2(0,-1) : Vector2.zero;
            rect.offsetMax = i == 0 ? new Vector2(1,0) : i == 2 ? new Vector2(0,1) : Vector2.zero;
        }
        return result;
    }
    internal static GameObject Panel(GameObject parent, string name, float x, float y, float width, float height, Color color,
        int radius = RenderingGeometry.ControlRadius)
    {
        var face = UiElements.Image(parent.transform, name, color, false).gameObject;
        UiSurfaceAssets.Fill(face.GetComponent<Image>(), radius);
        UiElements.Place(face, x, y, width, height);
        Frame(face, new Color(.40f,.47f,.42f,1), radius);
        return face;
    }
    internal static void Scene(GameObject parent, string theme, bool sidebar = true)
    {
        parent.GetComponent<Image>().color = new Color(.12f,.16f,.15f,1);
        UiSurfaceAssets.Fill(parent.GetComponent<Image>(), RenderingGeometry.WindowRadius);
        Frame(parent, new Color(.55f,.58f,.49f,1), RenderingGeometry.WindowRadius);
        var scene = UiElements.Image(parent.transform, "OperationSurface", Color.white, false);
        scene.sprite = UiSurfaceAssets.Artwork("workroom_panel_"+theme);
        UiElements.Place(scene.gameObject, sidebar ? SceneX : 6, SceneY, 528, 352);
        if (sidebar) Panel(parent, "BodyInformation", 10, 40, 150, 350, new Color(.14f,.19f,.17f,.97f));
    }
    internal static void Update(Canvas owner, bool allowPress)
    {
        if (!Input.GetMouseButton(0)) pressed = null;
        if (!byCanvas.TryGetValue(owner.ReferenceKey(), out var windows)) return;
        var point = (Vector2)Input.mousePosition;
        WindowButtons front = null;
        var index = -1;
        foreach (var window in windows)
        {
            if (!UiElements.Alive(window.Root) || !window.Root.activeInHierarchy ||
                !RectTransformUtility.RectangleContainsScreenPoint(UiElements.Rect(window.Root), point, null)) continue;
            var sibling = window.Root.transform.GetSiblingIndex();
            if (sibling > index) { index = sibling; front = window; }
        }
        GameObject target = null;
        var targetRead = false;
        foreach (var window in windows)
        {
            if (!UiElements.Alive(window.Root) || !window.Root.activeInHierarchy) continue;
            var canHover = allowPress && Input.mousePresent && ReferenceEquals(front, window);
            UpdateButtons(window, point, canHover, ref target, ref targetRead);
        }
    }

    private static void UpdateButtons(WindowButtons group, Vector2 point, bool canHover, ref GameObject target, ref bool targetRead)
    {
        // Only the top-level window determines occlusion. Nested branches gate visibility only.
        foreach (var binding in group.Buttons)
        {
            if (!binding.Root.activeInHierarchy) continue;
            var hover = canHover && RectTransformUtility.RectangleContainsScreenPoint(UiElements.Rect(binding.Root), point, null)
                && binding.Context.Owner.UiState.AllowsButton(binding.Context, binding.Root);
            if (hover)
            {
                if (!targetRead) { target = UiPointer.Target(); targetRead = true; }
                hover = target != null && (target.ReferenceKey() == binding.Root.ReferenceKey() || target.transform.IsChildOf(binding.Root.transform));
            }
            if (hover && binding.Button.interactable && Input.GetMouseButtonDown(0)) pressed = binding;
            Paint(binding, !binding.Button.interactable ? 4 : hover && ReferenceEquals(pressed, binding) ? 2 : hover ? 1 : binding.Selected ? 3 : 0);
        }
        foreach (var child in group.Children)
            if (child.Root.activeInHierarchy) UpdateButtons(child, point, canHover, ref target, ref targetRead);
    }
    private static void Paint(Binding binding, int state)
    {
        if (binding.State == state) return;
        binding.State = state;
        if (!binding.Slot && !binding.Museum && binding.Style != SkinStyle.Secondary)
        {
            PaintStyled(binding, state);
            return;
        }
        var c = state switch { 1 => new Color(.38f,.43f,.33f,1), 2 => new Color(.14f,.20f,.16f,1),
            3 => new Color(.28f,.37f,.24f,1), 4 => new Color(.18f,.21f,.19f,1), _ => new Color(.29f,.34f,.29f,1) };
        if (binding.Museum) c = state switch { 1 => new Color(.14f,.23f,.18f,1),
            2 => new Color(.045f,.09f,.075f,1), 4 => new Color(.09f,.12f,.10f,1),
            _ => new Color(.07f,.14f,.11f,1) };
        if (binding.Slot) c.a = state == 0 ? .27f : state == 4 ? .20f : .65f;
        binding.Face.color = c;
        var edge = state == 1 || state == 2 || state == 3 ? new Color(.88f,.78f,.47f,1) :
            state == 4 ? new Color(.32f,.36f,.31f,1) : new Color(.64f,.66f,.56f,1);
        if (binding.Museum) edge = state == 4 ? new Color(.34f,.31f,.22f,1) :
            state is 1 or 2 ? new Color(.95f,.79f,.39f,1) : new Color(.68f,.53f,.27f,1);
        foreach (var line in binding.Edges) line.color = edge;
        if (UiElements.Alive(binding.Label)) binding.Label.color = state == 4 ? new Color(.45f,.49f,.43f,1) : new Color(.93f,.92f,.81f,1);
    }
    private static void PaintStyled(Binding binding, int state)
    {
        var gold = new Color(.878f,.780f,.471f,1);
        var ink = new Color(.933f,.918f,.867f,.70f);
        var face = new Color(gold.r,gold.g,gold.b,0);
        var edge = new Color(.353f,.388f,.333f,1);
        var label = ink;
        switch (binding.Style)
        {
            case SkinStyle.Primary:
                face.a = state == 1 ? .17f : state == 2 ? .07f : .10f;
                edge = new Color(gold.r,gold.g,gold.b,state is 1 or 2 ? 1 : .55f); label = gold;
                break;
            case SkinStyle.Ghost:
                face.a = state == 1 ? .06f : state == 2 ? .12f : 0;
                if (binding.Card) { face = state is 1 or 2 ? new Color(.165f,.220f,.192f,1) : new Color(.133f,.180f,.157f,1); edge.a = .2f; }
                if (state is 1 or 2) { edge = new Color(gold.r,gold.g,gold.b,.55f); label = gold; }
                break;
            case SkinStyle.Danger:
                face = new Color(.878f,.627f,.486f,state == 1 ? .18f : state == 2 ? .07f : .10f);
                edge = new Color(.878f,.627f,.486f,state is 1 or 2 ? 1 : .5f);
                label = new Color(.910f,.639f,.514f,1);
                break;
        }
        if (state == 3)
        {
            face = new Color(gold.r,gold.g,gold.b,.10f);
            edge = new Color(gold.r,gold.g,gold.b,.55f); label = gold;
        }
        if (state == 4) { face.a *= .4f; edge.a *= .4f; label.a *= .4f; }
        binding.Face.color = face;
        foreach (var line in binding.Edges) line.color = edge;
        if (UiElements.Alive(binding.Label)) binding.Label.color = label;
    }
    internal static void Forget(Canvas owner)
    {
        var dead = new List<UiReference>();
        foreach (var pair in bindings)
            if (!UiElements.Alive(pair.Value.Owner) || pair.Value.Owner.ReferenceKey() == owner.ReferenceKey()) dead.Add(pair.Key);
        foreach (var key in dead)
        {
            var binding = bindings[key];
            byCanvas.Remove(binding.Owner.ReferenceKey());
            if (ReferenceEquals(pressed, binding)) pressed = null;
            bindings.Remove(key);
        }
    }
}
