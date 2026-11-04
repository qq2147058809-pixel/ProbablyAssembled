#nullable disable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PCExpansion;

// Native widgets and UIDragHandler own presentation and movement. This adapter
// owns only the shop context, click/drag distinction and global layout preference.
internal sealed class ShopEntryButton
{
    private readonly WorkroomUiContext context;
    private readonly RectTransform rect, reference;
    private readonly Vector2 relativeSize;
    private Vector2 position, referenceSize;
    private readonly CustomUIElement element;
    private readonly UIDragHandler dragger;
    private readonly Func<bool> canActivate;
    private readonly ShopEntryPositions positions;
    private readonly string id;
    private bool dragging, pointerOwned;
    private int pointerFrame = -1, neutralFrames;
    internal GameObject Root => element.root;
    internal bool IsDragging => dragging;
    internal bool OwnsMousePress { get { SamplePointer(); return pointerOwned; } }

    internal ShopEntryButton(WorkroomUiContext context, Transform parent, string id,
        Sprite art, Rect defaultRect, string tooltip, Action click, Func<bool> canActivate)
    {
        this.context = context; this.canActivate = canActivate;
        reference = parent.As<RectTransform>();
        relativeSize = new Vector2(defaultRect.width / 1280f, defaultRect.height / 720f);
        var manager = CustomUIManager.Instance;
        if (manager == null) throw new InvalidOperationException("原版Mod界面尚未就绪。");
        var root = manager.SpawnElement(CustomUIManager.ElementKind.CloseButton, parent, null, id);
        if (!UiElements.Alive(root)) throw new InvalidOperationException("原版图按钮预制件不可用。");
        element = CustomUIElement.Bind(root, id);
        element.SetSprite(art).SetTooltip(tooltip).OnClick(context.Bind(() =>
        {
            if (!dragging && canActivate()) click();
        }));
        element.button.transition = Selectable.Transition.ColorTint;
        element.button.navigation = new Navigation { mode = Navigation.Mode.None };
        element.image.type = Image.Type.Simple;
        element.image.preserveAspect = true;
        rect = UiElements.Rect(root);
        var center = new Vector2(.5f, .5f);
        if (rect.anchorMin != center) rect.anchorMin = center;
        if (rect.anchorMax != center) rect.anchorMax = center;
        if (rect.pivot != center) rect.pivot = center;
        this.id = id;
        positions = context.Owner.ShopEntries;
        position = positions.Read(id, defaultRect);
        Reflow();
        Clamp();
        // Establish the final non-Canvas parent before native Awake caches its Canvas.
        dragger = root.AddComponent<UIDragHandler>();
        dragger.id = "pcexpansion.shop." + id;
        dragger.ignoreClamp = true; // Clamp to the visible shop reference, not the whole screen.
        // Shared artwork is uploaded without CPU pixels; native alpha hit tests require readable textures.
        element.image.alphaHitTestMinimumThreshold = art.texture.isReadable ? .05f : 0;
        var gesture = root.AddComponent<ShopEntryGesture>();
        gesture.Entry = this;
    }

    internal static bool IsEntry(UIDragHandler source) => UiElements.Alive(source) &&
        source.GetComponent<ShopEntryGesture>() != null;

    internal static bool AllowDrag(UIDragHandler source, string phase)
    {
        var marker = UiElements.Alive(source) ? source.GetComponent<ShopEntryGesture>() : null;
        var entry = marker?.Entry;
        if (entry == null || !ReferenceEquals(entry.dragger, source) || !entry.Current) return false;
        if (phase == "OnDrag" || phase == "Drag")
            return entry.dragging || NativeGameAccess.CurrentUiDragger?.ReferenceKey() == source.ReferenceKey();
        if (phase == "OnEndDrag" || phase == "End") return entry.dragging;
        return entry.canActivate() && !WorkroomNativeContext.PendingGesture();
    }

    private bool Current => context.IsCurrent && context.Owner.ShopEntryVisible &&
        UiElements.Alive(Root) && Root.activeInHierarchy && NativeUiHooks.Ready && Time.timeScale > 0;

    internal void Update(bool available)
    {
        SamplePointer();
        if (!UiElements.Alive(Root)) return;
        if (dragging && NativeGameAccess.CurrentUiDragger?.ReferenceKey() != dragger.ReferenceKey()) FinishDrag();
        // Availability may include our native drag latch. It cannot cancel its own gesture.
        var enabled = Current && (dragging || available);
        if (!dragging && dragger.enabled != enabled) dragger.enabled = enabled;
        if (element.button.interactable != enabled) element.button.interactable = enabled;
        Reflow();
        Clamp();
        if (dragging) position = ReadPosition(referenceSize);
    }

    private void Reflow()
    {
        var size = reference.rect.size;
        if (size == referenceSize) return;
        if (dragging) position = ReadPosition(referenceSize);
        referenceSize = size;
        var dimensions = Vector2.Scale(relativeSize, size);
        if (rect.sizeDelta != dimensions) rect.sizeDelta = dimensions;
        rect.anchoredPosition = new Vector2((position.x - .5f) * size.x, (.5f - position.y) * size.y);
    }

    private Vector2 ReadPosition(Vector2 size) =>
        new(rect.anchoredPosition.x / size.x + .5f, .5f - rect.anchoredPosition.y / size.y);

    private void Clamp()
    {
        var half = rect.sizeDelta * .5f;
        var point = rect.anchoredPosition;
        var bounds = reference.rect;
        point.x = Mathf.Clamp(point.x, bounds.xMin + half.x, bounds.xMax - half.x);
        point.y = Mathf.Clamp(point.y, bounds.yMin + half.y, bounds.yMax - half.y);
        if (rect.anchoredPosition != point) rect.anchoredPosition = point;
    }

    internal void Begin(PointerEventData data)
    {
        if (data.button != PointerEventData.InputButton.Left || !Current) return;
        // The native input module dispatches click before EndDrag. Suppress at Begin.
        data.eligibleForClick = false;
        dragging = NativeGameAccess.CurrentUiDragger?.ReferenceKey() == dragger.ReferenceKey();
        pointerOwned = true; neutralFrames = 0;
    }

    internal void End(PointerEventData data)
    {
        if (data.button == PointerEventData.InputButton.Left) FinishDrag();
    }

    private void FinishDrag()
    {
        if (!dragging) return;
        if (!Current) { dragging = false; return; }
        Reflow();
        dragging = false;
        Clamp();
        position = ReadPosition(referenceSize);
        try { positions.Save(id, position); }
        catch (Exception error) { Core.Log?.Warning("店铺入口位置暂未保存：" + error.Message); }
    }

    private void SamplePointer()
    {
        if (pointerFrame == Time.frameCount) return;
        pointerFrame = Time.frameCount;
        if (Input.GetMouseButtonDown(0) && Current && canActivate() && EventSystem.current != null)
        {
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = Input.mousePosition }, hits);
            foreach (var hit in hits)
            {
                if (!UiElements.Alive(hit.gameObject)) continue;
                if (hit.gameObject.transform == Root.transform || hit.gameObject.transform.IsChildOf(Root.transform))
                { pointerOwned = true; neutralFrames = 0; }
                break;
            }
        }
        if (!pointerOwned) return;
        var neutral = !Input.GetMouseButton(0) && !Input.GetMouseButtonDown(0) && !Input.GetMouseButtonUp(0);
        neutralFrames = neutral ? neutralFrames + 1 : 0;
        if (neutralFrames >= 2) pointerOwned = false;
    }

    internal void Disabled() { dragging = false; }

}

// Borrow the native rear layer; only this host and its descendants belong to us.
internal sealed class ShopEntrySurface : IDisposable
{
    private readonly RectTransform layer;
    private readonly ShopEntryLayer ordering;
    internal Canvas Canvas { get; }
    internal GameObject Root { get; }
    internal GameObject Reference { get; }

    internal ShopEntrySurface(WorkroomUiContext context, string name)
    {
        var manager = CustomUIManager.Instance;
        layer = manager != null ? manager.GetLayerRoot("rear") : null;
        if (!UiElements.Alive(layer)) throw new InvalidOperationException("原版rear界面层尚未就绪。");
        Canvas = layer.GetComponentInParent<Canvas>();
        Root = UiElements.New(name, layer);
        try
        {
            UiElements.Stretch(Root);
            UiElements.Rect(Root).pivot = new Vector2(.5f, .5f);
            Root.transform.SetAsFirstSibling();
            var ownCanvas = Root.AddComponent<Canvas>();
            ownCanvas.renderMode = Canvas.renderMode;
            ownCanvas.worldCamera = Canvas.worldCamera;
            ownCanvas.targetDisplay = Canvas.targetDisplay;
            Root.AddComponent<GraphicRaycaster>();
            ordering = Root.AddComponent<ShopEntryLayer>();
            ordering.Initialize(Canvas);
            Root.AddComponent<WorkroomUiOwner>().Context = context;
            Reference = UiElements.New(name + ".Reference", Root.transform);
            var rect = UiElements.Rect(Reference);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            Configure(WorkroomNativeContext.StoreViewport());
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void Configure(Rect viewport)
    {
        ordering.Synchronize();
        var camera = Canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : Canvas.worldCamera;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, viewport.min, camera, out var min) ||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, viewport.max, camera, out var max))
            throw new InvalidOperationException("店铺视口无法投影到原版rear界面层。");
        var rect = UiElements.Rect(Reference);
        var size = max - min;
        var position = (min + max) * .5f - layer.rect.center;
        if (rect.sizeDelta != size) rect.sizeDelta = size;
        if (rect.anchoredPosition != position) rect.anchoredPosition = position;
        if (rect.localScale != Vector3.one) rect.localScale = Vector3.one;
    }

    public void Dispose()
    {
        if (!UiElements.Alive(Root)) return;
        Root.SetActive(false);
        UnityEngine.Object.Destroy(Root);
    }
}

// Runs before the native input managers so E and a click in the same frame
// use the same visual and raycast order. Only the two active shop hosts tick.
[DefaultExecutionOrder(-32000)]
internal sealed class ShopEntryLayer : MonoBehaviour
{
    private Canvas source, canvas;

    internal void Initialize(Canvas sourceCanvas)
    {
        source = sourceCanvas;
        canvas = GetComponent<Canvas>();
        Synchronize();
    }

    internal void Synchronize()
    {
        if (!UiElements.Alive(canvas) || !UiElements.Alive(source)) return;
        var raised = Application.isFocused && Input.GetKey(KeyCode.E);
        var order = raised ? source.sortingOrder : -2;
        if (canvas.sortingLayerID != source.sortingLayerID) canvas.sortingLayerID = source.sortingLayerID;
        if (canvas.sortingOrder != order) canvas.sortingOrder = order;
        // In the raised state, share rear's graphic depth so dialogue stays above us.
        if (canvas.overrideSorting == raised) canvas.overrideSorting = !raised;
    }

    private void OnEnable() => Synchronize();
    private void Update() => Synchronize();
    private void OnApplicationFocus(bool focused) => Synchronize();
}


internal sealed class ShopEntryGesture : MonoBehaviour, IBeginDragHandler, IEndDragHandler
{
    internal ShopEntryButton Entry;
    public void OnBeginDrag(PointerEventData data) => Entry?.Begin(data);
    public void OnEndDrag(PointerEventData data) => Entry?.End(data);
    private void OnDisable() => Entry?.Disabled();
}


// Config entries belong to the Driver lifetime, not disposable scene buttons.
internal sealed class ShopEntryPositions
{
    private IModPreferenceGroup preferences;
    private readonly Dictionary<string, (IModPreference<float> X, IModPreference<float> Y)> entries = new();

    internal Vector2 Read(string id, Rect defaults)
    {
        if (!entries.TryGetValue(id, out var saved))
        {
            preferences ??= ModRuntime.Preferences.CreateCategory("PCExpansionShopEntries", LanguageText.Get("workroom.shop.layout"));
            var label = LanguageText.Get("workroom.shop." + (string.Equals(id, "key", StringComparison.OrdinalIgnoreCase) ? "key" : "storage"));
            saved = (preferences.CreateEntry(id + ".X", defaults.center.x / 1280f, LanguageText.Get("workroom.shop.x", label)),
                preferences.CreateEntry(id + ".Y", defaults.center.y / 720f, LanguageText.Get("workroom.shop.y", label)));
            entries.Add(id, saved);
        }
        return new Vector2(float.IsFinite(saved.X.Value) ? saved.X.Value : defaults.center.x / 1280f,
            float.IsFinite(saved.Y.Value) ? saved.Y.Value : defaults.center.y / 720f);
    }

    internal void Save(string id, Vector2 point)
    {
        var saved = entries[id];
        saved.X.Value = point.x; saved.Y.Value = point.y;
        preferences.Save();
    }
}
