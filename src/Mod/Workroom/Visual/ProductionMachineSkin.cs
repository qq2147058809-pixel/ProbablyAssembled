using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PCExpansion;

internal static class ProductionMachineSkin
{
    internal static readonly Color Header = new(.18f, .29f, .24f, 1f);
    // Exact fill/line colors used by WorkroomInventoryUi's real table grid.
    internal static readonly Color ModuleCell = new(142f / 255f, 155f / 255f, 139f / 255f, 1f);
    internal static readonly Color ModuleLine = new(.33f, .39f, .35f, .62f);
    private static readonly ConditionalWeakTable<PixelWindow, object> windows = new();
    private static readonly ConditionalWeakTable<GameGridInventory, object> grids = new();
    private static readonly FieldInfo nativeClose = typeof(PixelWindow).GetField("topCloseButton", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new MissingFieldException(typeof(PixelWindow).FullName, "topCloseButton");
    private static readonly FieldInfo cells = typeof(GameGridInventory).GetField("dynamicBackgrounds", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new MissingFieldException(typeof(GameGridInventory).FullName, "dynamicBackgrounds");

    internal sealed class Rim
    {
        internal readonly GameObject Root;
        private readonly Image top, left, bottom, right;
        private readonly Image? rounded;

        internal Rim(Transform parent, string name, bool keycap = false)
        {
            Root = UiElements.New(name, parent);
            UiElements.Stretch(Root);
            if (keycap)
            {
                rounded = UiElements.Image(Root.transform, "RoundedRim", Color.white, false);
                UiSurfaceAssets.Outline(rounded, RenderingGeometry.ControlRadius);
                UiElements.Stretch(rounded.gameObject);
            }
            top = Edge("Top", new Vector2(0, 1), Vector2.one, new Vector2(0, -1), Vector2.zero);
            left = Edge("Left", Vector2.zero, new Vector2(0, 1), Vector2.zero, new Vector2(1, 0));
            bottom = Edge("Bottom", Vector2.zero, new Vector2(1, 0), Vector2.zero, new Vector2(0, 1));
            right = Edge("Right", new Vector2(1, 0), Vector2.one, new Vector2(-1, 0), Vector2.zero);
            if (keycap)
            {
                // Straight highlights stop at the same radius as the shared
                // browser keycap; the rounded rim owns the corners.
                foreach (var edge in new[] { top, bottom })
                {
                    var rect = edge.rectTransform;
                    rect.offsetMin += new Vector2(RenderingGeometry.ControlRadius, 0);
                    rect.offsetMax -= new Vector2(RenderingGeometry.ControlRadius, 0);
                }
                foreach (var edge in new[] { left, right })
                {
                    var rect = edge.rectTransform;
                    rect.offsetMin += new Vector2(0, RenderingGeometry.ControlRadius);
                    rect.offsetMax -= new Vector2(0, RenderingGeometry.ControlRadius);
                }
            }
        }
        private Image Edge(string name, Vector2 minimum, Vector2 maximum, Vector2 from, Vector2 to)
        {
            var image = UiElements.Image(Root.transform, name, Color.white, false);
            var rect = image.rectTransform;
            rect.anchorMin = minimum; rect.anchorMax = maximum;
            rect.offsetMin = from; rect.offsetMax = to;
            return image;
        }
        internal void Paint(Color surface, bool inset, bool disabled = false)
        {
            var light = Color.Lerp(surface, Color.white, disabled ? .08f : .30f);
            var dark = Color.Lerp(surface, Color.black, disabled ? .10f : .46f);
            top.color = left.color = inset ? dark : light;
            bottom.color = right.color = inset ? light : dark;
            if (rounded != null) rounded.color = inset ? light : dark;
        }
    }

    internal static void EnablePanelDrops(PixelWindow window)
    {
        var surface = UiElements.Image(window.rectTransform, "MachineDropSurface", Color.clear, true);
        UiElements.Stretch(surface.gameObject);
        surface.transform.SetAsFirstSibling();
    }

    internal static void Apply(PixelWindow window)
    {
        if (windows.TryGetValue(window, out _)) return;
        windows.Add(window, new object());
        var original = (TreeNodeRender)nativeClose.GetValue(window)!;
        // Native Validate only changes this image's enabled flag, sprite and
        // position. A transparent parent cannot restore the old square artwork.
        original.image.color = Color.clear;
        original.image.raycastTarget = false;
        original.eventHandler.mouseDownFunc.Clear();
        original.eventHandler.mouseEnterFunc.Clear();
        original.eventHandler.mouseExitFunc.Clear();
        original.eventHandler.mouseUpFunc.Clear();
        original.eventHandler.mouseClickFunc.Clear();
        var close = new ProductionMachineButton("×", () => WindowsHandler.CloseWindow(window), 14, 14).LightKeycap();
        close.handler.SetParent(original);
        MachineryStyle.Place(close.handler, 1, 1, 14, 14);
        // Fixed workroom windows participate in the native keyboard Escape set.
        // The actual host later appends its flush-on-close callback.
        window.closeCallback ??= () => { };
        window.Validate();
        var frame = MachineryStyle.BevelFrame;
        var intake = MachineryStyle.Intake;
        foreach (var node in window.handler.GetComponentsInChildren<TreeNodeRender>(true))
        {
            if (node.element is MachineryPanel panel)
                panel.label?.SetPlateColor(WorkroomPanelSkin.Teal).SetTextColor(WorkroomPanelSkin.Field);
            if (node.parent == window.handler && node.text != null) node.text.color = WorkroomPanelSkin.Ink;
            var image = node.image;
            if (image == null || image.sprite == null) continue;
            if (image.sprite == frame || image.sprite == intake)
            {
                var enabled = image.enabled;
                var recessed = image.sprite == intake;
                var fill = recessed ? WorkroomPanelSkin.Field :
                    node.parent == window.handler ? Header : WorkroomPanelSkin.Paper;
                MachineryStyle.SetFlat(node, fill);
                image.enabled = enabled;
                if (!window.canMove && enabled) image.raycastTarget = true;
                var rim = new Rim(node.transform, recessed ? "ServiceIntakeRim" : "ServiceShellRim");
                rim.Paint(fill, recessed);
                rim.Root.SetActive(enabled);
            }
        }
    }
    internal static void ApplyModules(GameGridInventory modules)
    {
        if (grids.TryGetValue(modules, out _)) return;
        grids.Add(modules, new object());
        modules.ForceRecomputeDynamicBackground();
        RefreshModuleCells(modules);
    }
    // The native upgrade and load paths both call SetShape on the existing bay.
    [HarmonyLib.HarmonyPatch(typeof(GameGridInventory), nameof(GameGridInventory.SetShape), new[] { typeof(string), typeof(int) })]
    private static class ModuleBayReshaped
    {
        private static void Postfix(GameGridInventory __instance)
        {
            if (grids.TryGetValue(__instance, out _)) RefreshModuleCells(__instance);
        }
    }
    private static void RefreshModuleCells(GameGridInventory modules)
    {
        var backgrounds = (List<TreeNodeRender>)cells.GetValue(modules)!;
        var shape = modules.inventoryShape;
        var size = UISettings.current.gridSize;
        for (var y = 0; y < shape.height; y++)
            for (var x = 0; x < shape.width; x++)
            {
                var cell = backgrounds[(y + 1) * (shape.width + 2) + x + 1];
                var existing = cell.transform.Find("ServiceInventoryCell");
                var usable = shape.GetLocal(x, y) == 0;
                if (existing != null)
                {
                    existing.gameObject.SetActive(usable);
                    if (usable)
                    {
                        existing.Find("Right").gameObject.SetActive(shape.GetLocal(x + 1, y) != 0);
                        existing.Find("Bottom").gameObject.SetActive(shape.GetLocal(x, y + 1) != 0);
                    }
                    continue;
                }
                if (!usable) continue;
                // Native cells retain their own render/raycast/placement behavior.
                // Their child artwork is opaque and follows native visibility,
                // without changing inventory shape or intercepting any pointer.
                var fill = UiElements.Image(cell.transform, "ServiceInventoryCell", ModuleCell, false);
                UiElements.Place(fill.gameObject, 0, 0, size, size);
                GameObject Line(string name, float px, float py, float width, float height)
                {
                    var line = UiElements.Image(fill.transform, name, ModuleLine, false);
                    UiElements.Place(line.gameObject, px, py, width, height);
                    return line.gameObject;
                }
                Line("Top", 0, 0, size, 1);
                Line("Left", 0, 0, 1, size);
                Line("Right", size - 1, 0, 1, size).SetActive(shape.GetLocal(x + 1, y) != 0);
                Line("Bottom", 0, size - 1, size, 1).SetActive(shape.GetLocal(x, y + 1) != 0);
            }
    }
}
internal sealed class ProductionMachineButton : MachineryButton
{
    private readonly TreeNodeRender face;
    private readonly TextMeshProUGUI caption;
    private PreStatus paintStatus;
    private readonly ProductionMachineSkin.Rim rim;
    private bool lightKeycap;

    internal ProductionMachineButton(string text, Action click, int width = -1, int height = -1)
        : base(text, click, width, height)
    {
        face = handler.transform.Find("Node (MachineryButton)").GetComponent<TreeNodeRender>();
        caption = handler.GetComponentInChildren<TextMeshProUGUI>(true);
        rim = new ProductionMachineSkin.Rim(face.transform, "ServiceKeycapRim", true);
        PaintState();
    }

    internal ProductionMachineButton LightKeycap() { lightKeycap = true; PaintState(); return this; }

    private void Paint(Color fill, Color ink)
    {
        if (face == null || caption == null) return;
        var shown = face.image.enabled;
        UiSurfaceAssets.Fill(face.image, RenderingGeometry.ControlRadius);
        face.image.color = fill;
        face.image.enabled = shown;
        // Native Validate still sees the previous press state during a transition.
        // Keep its horizontal layout and place the caption from the state being painted.
        var position = caption.rectTransform.anchoredPosition;
        position.y = !isDisabled && paintStatus == PreStatus.Press ? -1 : 0;
        caption.rectTransform.anchoredPosition = position;
        caption.color = ink;
        rim.Root.SetActive(shown);
        rim.Paint(fill, !isDisabled && paintStatus == PreStatus.Press, isDisabled);
    }
    private void PaintState()
    {
        var colors = ServerRoomBrowserTheme.Controls;
        var tint = isDisabled ? colors.disabledColor : paintStatus == PreStatus.Press ? colors.pressedColor :
            paintStatus == PreStatus.Hover ? colors.highlightedColor : colors.normalColor;
        var fill = lightKeycap ? ProductionMachineSkin.ModuleCell : ProductionMachineSkin.Header;
        var ink = lightKeycap ? WorkroomPanelSkin.Field : WorkroomPanelSkin.Ink;
        Paint((isDisabled ? Color.Lerp(fill, WorkroomPanelSkin.Field, .6f) : fill) * tint,
            isDisabled ? Color.Lerp(fill, ink, .45f) : ink);
    }
    public override void Validate() { base.Validate(); PaintState(); }
    // Native Hover/Press/Defocus update currentPreStatus only after these
    // callbacks. Set the paint state first, before base ApplyState calls Validate.
    protected override void OnHover() { paintStatus = PreStatus.Hover; base.OnHover(); }
    protected override void OnPress() { paintStatus = PreStatus.Press; base.OnPress(); }
    protected override void OnDefocus() { paintStatus = PreStatus.None; base.OnDefocus(); }
    protected override void OnHide() { base.OnHide(); if (rim != null) rim.Root.SetActive(false); }

}
