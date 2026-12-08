#nullable disable
using System;
using System.Collections.Generic;
using HarmonyLib;
using EPOOutline;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PCExpansion;

/// <summary>原按钮保留点击；原生 Interactable/Outliner 将物件轮廓绘入自有透明层。</summary>
internal sealed class EntryOutlineView : IDisposable
{
    private sealed class Entry
    {
        internal GameObject Button, Proxy;
        internal Interactable Interaction;
        internal EntryTooltips.Source Source;
        internal TooltipContainer Tooltip;
        internal Outlinable Outline;
        internal bool InRoom, Ready;
        internal Func<string> Description;
        internal Func<bool> UiHover;
        internal Func<Rect> UiRect;
        internal Sprite UiSprite;
    }

    private static readonly List<EntryOutlineView> live = new();
    private static readonly Dictionary<UiReference, Interactable> interactions = new();
    private static int nextRenderScene;
    private readonly List<Entry> entries = new();
    private readonly List<Mesh> meshes = new();
    private GameObject scene;
    private Camera camera;
    private RenderTexture buffer;
    private RawImage roomImage, shopImage;
    private Material backgroundMaterial;
    private readonly Sprite sourceBackground;
    private readonly Color? hoverColor;
    private bool disposed;
    private Entry drawn;
    private Rect drawnRect;
    private Color drawnColor;
    private Vector2Int drawnScreen;
    private float drawnProjection, drawnAspect;

    internal EntryOutlineView(Sprite background = null, Color? hoverColor = null)
    { sourceBackground = background; this.hoverColor = hoverColor; live.Add(this); }
    internal bool Alive => !disposed && OwnedUiCleanup.IsAlive(scene) &&
        OwnedUiCleanup.IsAlive(camera) && OwnedUiCleanup.IsAlive(buffer);

    private void Build(Transform roomSpace, Transform shopSpace)
    {
        if (OwnedUiCleanup.IsAlive(scene)) return;
        scene = new GameObject("PCExpansion.EntryOutlineScene");
        // Vanilla cameras include every layer. Keep these render-only proxies far outside their view.
        // Workroom and server-room views coexist. Each camera must exclude the other owner's proxies.
        scene.transform.position = new Vector3(100000 + nextRenderScene++ * 100, 100000, 0);
        var cameraObject = new GameObject("EntryOutlineCamera");
        cameraObject.transform.SetParent(scene.transform, false);
        cameraObject.transform.localPosition = new Vector3(6.4f, -3.6f, -10);
        camera = cameraObject.AddComponent<Camera>();
        camera.enabled = false;
        camera.orthographic = true;
        camera.orthographicSize = 3.6f;
        camera.aspect = 1280f / 720;
        camera.nearClipPlane = .1f;
        camera.farClipPlane = 50;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.clear;
        camera.cullingMask = 1 << 31;
        camera.allowHDR = false;
        camera.allowMSAA = false;
        buffer = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
        buffer.name = "PCExpansion.EntryNativeOutline";
        buffer.filterMode = FilterMode.Point;
        buffer.wrapMode = TextureWrapMode.Clamp;
        if (!buffer.Create()) throw new InvalidOperationException("入口原生描边绘制层未创建。");
        camera.targetTexture = buffer;
        var outliner = cameraObject.AddComponent<Outliner>();
        outliner.OutlineLayerMask = long.MinValue;
        outliner.RenderStage = (RenderStage)1;
        outliner.PrimaryBufferSizeMode = (BufferSizeMode)0;
        outliner.PrimaryRendererScale = .75f;
        outliner.PrimarySizeReference = 960;
        outliner.BlurShift = 0;
        outliner.DilateShift = 1;
        outliner.BlurIterations = 1;
        outliner.DilateIterations = 1;
        outliner.DilateQuality = (DilateQuality)0;
        outliner.BlurType = (BlurType)1;

        roomImage = NewImage(roomSpace, "RoomNativeEntryOutline");
        // Above the background, below the existing fixed labels and interactive UI.
        roomImage.transform.SetSiblingIndex(1);
        if (shopSpace != null)
        {
            shopImage = NewImage(shopSpace, "ShopNativeEntryOutline");
            shopImage.transform.SetAsFirstSibling();
        }
    }

    private RawImage NewImage(Transform parent, string name)
    {
        var root = UiElements.New(name, parent);
        var image = root.AddComponent<RawImage>();
        image.texture = buffer;
        image.raycastTarget = false;
        image.color = Color.white;
        UiElements.Place(root, 0, 0, 1280, 720);
        root.SetActive(false);
        return image;
    }

    internal void AddRoom(GameObject button, Vector2[] contour, Transform roomSpace, Transform shopSpace, Func<string> description = null)
    {
        Build(roomSpace, shopSpace);
        if (!OwnedUiCleanup.IsAlive(backgroundMaterial))
        {
            var shader = Shader.Find("Sprites/Default");
            if (!OwnedUiCleanup.IsAlive(shader)) throw new InvalidOperationException("入口绘制材质缺失。");
            backgroundMaterial = new Material(shader);
            backgroundMaterial.mainTexture = (sourceBackground ?? UiSurfaceAssets.Artwork("workroom_background")).texture;
        }
        var proxy = NewProxy(button.name);
        // The boundary clips the original background's UVs, including concave stand recesses.
        var vertices = new Vector3[contour.Length];
        var uv = new Vector2[contour.Length];
        var colors = new Color32[contour.Length];
        var points = new EntryPresentation.Point[contour.Length];
        for (var i = 0; i < contour.Length; i++)
        {
            points[i] = new EntryPresentation.Point(contour[i].x, contour[i].y);
            vertices[i] = new Vector3(contour[i].x / 100, -contour[i].y / 100, 0);
            uv[i] = new Vector2(contour[i].x / 1280, 1 - contour[i].y / 720);
            colors[i] = new Color32(255, 255, 255, 255);
        }
        var triangles = EntryPresentation.Triangulate(points);
        var mesh = new Mesh();
        meshes.Add(mesh);
        mesh.name = "PCExpansion.EntryContour." + button.name;
        mesh.vertices = vertices;
        mesh.uv = uv;
        mesh.colors32 = colors;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();
        proxy.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = proxy.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = backgroundMaterial;
        Register(button, proxy, renderer, true, description);
    }

    internal void AddRoomSprite(GameObject button, Sprite sprite, Rect rect, Transform roomSpace, Transform shopSpace, Func<string> description = null) =>
        AddSprite(button, sprite, rect, roomSpace, shopSpace, true, description);

    // Canvas entries already own pointer events and native tooltips. Reuse only
    // the room's outline render pass, with bounds following the draggable UI.
    internal void AddUiSprite(GameObject button, Sprite sprite, Transform reference, Func<bool> hover, Func<Rect> rect)
    {
        Build(reference, null);
        UiElements.Stretch(roomImage.gameObject);
        var proxy = NewProxy(button.name);
        var renderer = proxy.AddComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        camera.cullingMask |= 1 << button.layer;
        var outline = button.AddComponent<Outlinable>();
        outline.OutlineLayer = 63;
        var target = new OutlineTarget(renderer, 0);
        target.CullMode = UnityEngine.Rendering.CullMode.Off;
        outline.TryAddTarget(target);
        outline.OutlineParameters.Color = NativeGameAccess.HoverColor;
        outline.enabled = false;
        entries.Add(new Entry { Button = button, Proxy = proxy, Outline = outline,
            InRoom = true, Ready = true, UiHover = hover, UiRect = rect, UiSprite = sprite });
    }

    private void AddSprite(GameObject button, Sprite sprite, Rect rect, Transform roomSpace, Transform shopSpace, bool inRoom, Func<string> description = null)
    {
        Build(roomSpace, shopSpace);
        var proxy = NewProxy(button.name);
        var renderer = proxy.AddComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        var scale = Mathf.Min(rect.width / sprite.bounds.size.x, rect.height / sprite.bounds.size.y) / 100;
        proxy.transform.localScale = new Vector3(scale, scale, 1);
        proxy.transform.localPosition = new Vector3(rect.center.x / 100, -rect.center.y / 100, 0);
        Register(button, proxy, renderer, inRoom, description);
    }

    private GameObject NewProxy(string name)
    {
        var proxy = new GameObject("EntryContour." + name);
        proxy.transform.SetParent(scene.transform, false);
        proxy.layer = 31;
        proxy.SetActive(false);
        return proxy;
    }

    private void Register(GameObject button, GameObject proxy, Renderer renderer, bool inRoom, Func<string> description = null)
    {
        // Native filtering reads the Outlinable owner's layer as well as its target Renderer.
        // Only this far-away camera changes; EPO layer 63 still limits outlines to our entries.
        camera.cullingMask |= 1 << button.layer;
        // Awake must find a valid Outlinable before the Interactable is added.
        var outline = button.AddComponent<Outlinable>();
        outline.OutlineLayer = 63;
        var target = new OutlineTarget(renderer, 0);
        target.CullMode = UnityEngine.Rendering.CullMode.Off;
        outline.TryAddTarget(target);
        outline.OutlineParameters.Color = NativeGameAccess.HoverColor;
        outline.enabled = false;
        var interaction = button.AddComponent<Interactable>();
        interaction.Native().outlinable = outline;
        interaction.isControlable = true;
        interaction.doNotOutline = false;
        interaction.isAvailable = false;
        var entry = new Entry { Button = button, Proxy = proxy, Interaction = interaction,
            Outline = outline, InRoom = inRoom, Description = description };
        entries.Add(entry);
        interactions.Add(interaction.ReferenceKey(), interaction);
        entry.Tooltip = button.AddComponent<TooltipContainer>();
        entry.Tooltip.Native().interactable = interaction;
        entry.Source = EntryTooltips.Register(entry.Tooltip, inRoom, UiElements.Rect(button), button.GetComponentInParent<GraphicRaycaster>(true));
    }

    internal void Update(bool roomReady, bool shopReady)
    {
        using var performance = PerformanceTrace.Begin(PerformanceTrace.Part.EntryHover);
        foreach (var entry in entries)
        {
            if (entry.UiHover != null) continue;
            var wasReady = entry.Ready;
            entry.Ready = entry.InRoom ? roomReady : shopReady;
            if (!entry.Ready && !wasReady) continue;
            entry.Interaction.isAvailable = entry.Ready;
            if (!entry.Ready)
            {
                if (entry.Description != null) EntryTooltips.Hide(entry.Tooltip);
                continue;
            }
            if (entry.Description != null)
            {
                entry.Tooltip.content = entry.Description();
            }
            else if (!entry.InRoom) entry.Tooltip.content = WorkroomPanels.Name(WorkroomPanels.Kind.Storage);
            else if (entry.Button.name == "Exit") entry.Tooltip.content = LanguageText.Get("workroom.trial.exit");
            else if (entry.Button.name == "ServerRoomKey") entry.Tooltip.content = LanguageText.Get("serverroom.m1.entry");
            else entry.Tooltip.content = WorkroomPanels.Name(Enum.Parse<WorkroomPanels.Kind>(entry.Button.name));
        }
        if (!roomReady && OwnedUiCleanup.IsAlive(roomImage) && roomImage.gameObject.activeSelf) roomImage.gameObject.SetActive(false);
        if (!shopReady && OwnedUiCleanup.IsAlive(shopImage) && shopImage.gameObject.activeSelf) shopImage.gameObject.SetActive(false);
    }

    internal static bool AllowNativeClick(Interactable target) => target == null ||
        !interactions.TryGetValue(target.ReferenceKey(), out var own) || !OwnedUiCleanup.IsAlive(own);

    internal static void LateUpdate()
    {
        UiPointer.BeginPass();
        try
        {
            foreach (var owner in live) owner.Draw();
            EntryTooltips.Update();
        }
        finally { UiPointer.EndPass(); }
    }

    private void Draw()
    {
        if (!Alive) return;
        GameObject hit = null;
        var readHit = false;
        Entry selected = null;
        foreach (var entry in entries)
        {
            if (!entry.Ready || !OwnedUiCleanup.IsAlive(entry.Button) || !entry.Button.activeInHierarchy) continue;
            if (entry.UiHover != null)
            {
                if (entry.UiHover()) selected = entry;
                continue;
            }
            if (!entry.Source.PointerInBounds()) continue;
            if (!readHit) { hit = UiPointer.Target(); readHit = true; }
            if (hit != null && hit.ReferenceKey() == entry.Button.ReferenceKey() && entry.Interaction.Native().isPointerOver)
                selected = entry;
        }

        if (drawn != selected)
        {
            if (drawn != null)
            {
                drawn.Proxy.SetActive(false);
                if (drawn.UiHover != null) drawn.Outline.enabled = false;
            }
            if (selected != null)
            {
                selected.Proxy.SetActive(true);
                if (selected.UiHover != null) selected.Outline.enabled = true;
            }
        }
        var room = selected != null && selected.InRoom;
        if (roomImage.gameObject.activeSelf != room) roomImage.gameObject.SetActive(room);
        if (OwnedUiCleanup.IsAlive(shopImage) && shopImage.gameObject.activeSelf != (selected != null && !room))
            shopImage.gameObject.SetActive(selected != null && !room);
        if (selected == null) { drawn = null; return; }

        var rect = selected.UiRect == null ? default : selected.UiRect();
        var color = hoverColor ?? selected.Outline.OutlineParameters.Color;
        var screen = new Vector2Int(Screen.width, Screen.height);
        if (room && camera.orthographicSize != 3.6f) camera.orthographicSize = 3.6f;
        if (selected == drawn && drawnRect == rect && drawnColor == color && drawnScreen == screen &&
            drawnProjection == camera.orthographicSize && drawnAspect == camera.aspect && buffer.IsCreated()) return;
        if (selected.UiHover != null)
        {
            var size = selected.UiSprite.bounds.size;
            var scale = Mathf.Min(rect.width / size.x, rect.height / size.y) / 100;
            selected.Proxy.transform.localScale = new Vector3(scale, scale, 1);
            selected.Proxy.transform.localPosition = new Vector3(rect.center.x / 100, -rect.center.y / 100, 0);
        }
        if (hoverColor.HasValue) selected.Outline.OutlineParameters.Color = color;
        using (PerformanceTrace.Begin(PerformanceTrace.Part.OutlineRender)) camera.Render();
        drawn = selected;
        drawnRect = rect;
        drawnColor = color;
        drawnScreen = screen;
        drawnProjection = camera.orthographicSize;
        drawnAspect = camera.aspect;
    }

    public void Dispose()
    {
        var cleanup = new OwnedUiCleanup();
        if (entries.Exists(entry => entry.UiHover == null))
            cleanup.Run("entry-tooltip", EntryTooltips.Reset);
        cleanup.Run("entry-render.stop", () => OwnedUiCleanup.Deactivate(scene));
        foreach (var entry in entries)
        {
            cleanup.Run("entry-outline.stop", () => { if (OwnedUiCleanup.IsAlive(entry.Outline)) entry.Outline.enabled = false; });
            if (entry.UiHover == null)
                cleanup.Run("entry-tooltip.unregister", () => EntryTooltips.Unregister(entry.Tooltip));
        }
        cleanup.Run("entry-render.images", () =>
        {
            if (OwnedUiCleanup.IsAlive(roomImage)) UnityEngine.Object.Destroy(roomImage.gameObject);
            if (OwnedUiCleanup.IsAlive(shopImage)) UnityEngine.Object.Destroy(shopImage.gameObject);
            roomImage = null; shopImage = null;
        });
        cleanup.Run("entry-render.scene", () =>
        {
            if (OwnedUiCleanup.IsAlive(camera)) camera.targetTexture = null;
            if (OwnedUiCleanup.IsAlive(scene)) UnityEngine.Object.Destroy(scene);
            scene = null; camera = null;
        });
        cleanup.Run("entry-render.texture", () =>
        {
            if (OwnedUiCleanup.IsAlive(buffer)) { buffer.Release(); UnityEngine.Object.Destroy(buffer); }
            buffer = null;
        });
        cleanup.Run("entry-render.material", () =>
        {
            if (OwnedUiCleanup.IsAlive(backgroundMaterial)) UnityEngine.Object.Destroy(backgroundMaterial);
            backgroundMaterial = null;
        });
        for (var i = 0; i < meshes.Count; i++)
        {
            var index = i;
            cleanup.Run("entry-render.mesh", () =>
            { if (OwnedUiCleanup.IsAlive(meshes[index])) UnityEngine.Object.Destroy(meshes[index]); meshes[index] = null; });
        }
        cleanup.ThrowIfFailed();
        foreach (var entry in entries)
            if (entry.UiHover == null) interactions.Remove(entry.Interaction.ReferenceKey());
        entries.Clear(); meshes.Clear();
        live.Remove(this);
        disposed = true;
    }
}

[HarmonyPatch(typeof(Interactable))]
internal static class WorkroomEntryHoverClickPatch
{
    private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        // UI Button owns the full press/click path; the extra native component supplies hover only.
        foreach (var name in new[] { "OnPointerClick", "HandleClick", "OnClick", "OnDoubleClick", "OnPointerDown", "OnPointerUp" })
            yield return AccessTools.DeclaredMethod(typeof(Interactable), name) ??
                throw new MissingMethodException(typeof(Interactable).FullName, name);
    }
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static bool Prefix(Interactable __instance) {
        var ui = WorkroomDriver.Current;
        if (ui?.Enabled != true) {  return true; }
        return EntryOutlineView.AllowNativeClick(__instance);
    }
}
