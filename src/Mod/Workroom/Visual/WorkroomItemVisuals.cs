using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using PCExpansion.Presentation.Workroom;

namespace PCExpansion;

// One compatibility projection shared by room, box and loose shop stock.
// Refresh is bounded by the active slot set and custody revision, not item count per frame.
internal sealed class WorkroomCandidateHighlight
{
    private readonly PlacementRuntime placement;
    private readonly WorkroomUiState uiState;
    internal WorkroomCandidateHighlight(WorkroomUiState uiState, PlacementRuntime placement)
    { this.uiState = uiState; this.placement = placement; }
    private string[] slots = Array.Empty<string>();
    private (long Epoch, long Revision, long Layout, string Locale, bool StateReady, bool CanCapture, bool ShopVisible)? shown;
    private readonly Dictionary<WorkroomItemCodec.Snapshot, string> matching = new();
    private readonly List<GameObject> nativeFrames = new();
    internal long Revision { get; private set; }

    internal void UpdateNative(bool shopVisible)
    {
        var state = uiState.Driver.Storage.State;
        var canCapture = !uiState.Driver.Storage.Busy && !uiState.Driver.Storage.CandidateCleanupPending;
        var ready = state.Ready;
        var next = (state.Epoch, state.Revision, uiState.SlotLayoutVersion, LanguageText.LocaleCode, ready, canCapture, shopVisible);
        if (shown == next) return;
        var current = ready && uiState.Pickers.Count != 0
            ? WorkroomPickerUi.HighlightSlots(uiState).OrderBy(s => s, StringComparer.Ordinal).ToArray()
            : Array.Empty<string>();
        ClearFrames();
        matching.Clear();
        slots = current;
        shown = next;
        Revision++;
        if (!shopVisible || slots.Length == 0 || !canCapture) return;
        try
        {
            foreach (var candidate in placement.Candidates(PlacementSource.Shop, id => CouldFit(id, slots)).Items)
            {
                if (!Matches(candidate.Item)) continue;
                var item = candidate.Native?.As<GameItemElement>();
                if (item == null || item.IsDestroyed() || item.rectTransform == null) continue;
                Frame(item.rectTransform, "PCExpansionCompatible", nativeFrames.Add);
            }
        }
        catch (Exception ex) { ClearFrames(); Core.Log?.Warning("[装配候选提示] " + ex.Message); }
    }

    // Reject only impossible model/slot combinations before native Capture.
    // Broken state, nested contents, tier and custody still use full checks.
    internal static bool CouldFit(string identifier, string[] targets)
    {
        if (WorkroomComponentTemplates.TryPart(identifier, out var family, out var partKind, out _))
            return Enumerable.Range(0, family.MaxCount(partKind)).Any(i => targets.Contains(WorkroomComponentAssembly.Slot(family, partKind, i)));
        var collection = CollectionCatalog.Find(identifier) != null;
        var tag = ComponentCatalog.Find(identifier)?.Owner.Tag;
        foreach (var machine in new[] { WorkroomMachineAssembly.Motherboard, WorkroomMachineAssembly.Case })
            foreach (var kind in WorkroomMachineAssembly.Kinds(machine))
            {
                var matches = collection ? kind == "gpu" && CollectionHardwareProfiles.CanInstall(identifier, kind, WorkroomMachineAssembly.Motherboard) :
                    tag != null && tag == WorkroomMachineAssembly.TypeTag(kind);
                if (matches && Enumerable.Range(0, WorkroomMachineAssembly.MaxCount(machine, kind)).Any(i => targets.Contains(WorkroomMachineAssembly.Slot(machine, kind, i)))) return true;
            }
        return false;
    }

    internal bool Matches(WorkroomItemCodec.Snapshot item) => Description(item).Length > 0;
    internal string Description(WorkroomItemCodec.Snapshot item)
    {
        if (slots.Length == 0) return "";
        if (matching.TryGetValue(item, out var cached)) return cached;
        var names = slots.Where(s => uiState.At(s) == null && placement?.Suitable(s, item) == true)
            .Select(SlotName).Distinct().ToArray();
        return matching[item] = names.Length == 0 ? "" : PlacementAdapter.Text("fits_slots", string.Join("、", names));
    }

    private static string SlotName(string slot)
    {
        foreach (var family in WorkroomComponentTemplates.All)
            foreach (var kind in family.Kinds)
                for (var i = 0; i < family.MaxCount(kind); i++)
                    if (WorkroomComponentAssembly.Slot(family, kind, i) == slot) return family.PartName(kind);
        foreach (var family in new[] { WorkroomMachineAssembly.Motherboard, WorkroomMachineAssembly.Case })
            foreach (var kind in WorkroomMachineAssembly.Kinds(family))
                for (var i = 0; i < WorkroomMachineAssembly.MaxCount(family, kind); i++)
                    if (WorkroomMachineAssembly.Slot(family, kind, i) == slot) return WorkroomMachineAssembly.Text(kind);
        return PlacementAdapter.Text("compatible");
    }

    internal static GameObject Frame(Transform parent, string name, Action<GameObject>? acquired = null)
    {
        var root = UiElements.New(name, parent);
        acquired?.Invoke(root);
        UiElements.Stretch(root);
        var color = new Color(1f, .9f, .48f, .95f);
        void Edge(string id, Vector2 min, Vector2 max, Vector2 pivot, Vector2 size)
        {
            var edge = UiElements.Image(root.transform, id, color, false);
            var rect = UiElements.Rect(edge.gameObject);
            rect.anchorMin = min; rect.anchorMax = max; rect.pivot = pivot;
            rect.anchoredPosition = Vector2.zero; rect.sizeDelta = size;
        }
        Edge("Top", new Vector2(0,1), Vector2.one, new Vector2(.5f,1), new Vector2(0,1));
        Edge("Bottom", Vector2.zero, new Vector2(1,0), new Vector2(.5f,0), new Vector2(0,1));
        Edge("Left", Vector2.zero, new Vector2(0,1), new Vector2(0,.5f), new Vector2(1,0));
        Edge("Right", new Vector2(1,0), Vector2.one, new Vector2(1,.5f), new Vector2(1,0));
        return root;
    }

    private void ClearFrames()
    {
        if (nativeFrames.Count == 0) return;
        var cleanup = new OwnedUiCleanup();
        foreach (var frame in nativeFrames.ToArray())
            cleanup.Run("highlight.frame", () =>
            {
                if (OwnedUiCleanup.IsAlive(frame)) UnityEngine.Object.Destroy(frame);
                var index = nativeFrames.FindIndex(value => ReferenceEquals(value, frame));
                if (index >= 0) nativeFrames.RemoveAt(index);
            });
        cleanup.ThrowIfFailed();
    }
    internal void ClearNative()
    {
        ClearFrames(); slots = Array.Empty<string>(); matching.Clear(); shown = null; Revision++;
    }
}

internal static class WorkroomWindowTools
{
    internal static Rect ScreenBounds(GameObject root)
    {
        var rect = UiElements.Rect(root);
        var min = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(new Vector3(rect.rect.xMin, rect.rect.yMin, 0)));
        var max = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(new Vector3(rect.rect.xMax, rect.rect.yMax, 0)));
        return new Rect(min, max - min);
    }

}

internal sealed class WorkroomDragPreview
{
    internal readonly GameObject Root;
    private readonly RectTransform rect;
    private readonly Image image;
    private readonly bool keepInFront;
    private (UiReference Sprite, Vector2 Size, int Orientation, bool Flipped)? pose;
    private Color? tint;

    internal WorkroomDragPreview(Transform parent, string name, string iconName, bool keepInFront)
    {
        this.keepInFront = keepInFront;
        Root = UiElements.New(name, parent);
        rect = UiElements.Rect(Root);
        rect.anchorMin = rect.anchorMax = new Vector2(.5f, .5f);
        rect.pivot = new Vector2(0, 1);
        image = UiElements.Image(Root.transform, iconName, Color.white, false);
        image.preserveAspect = true;
        Root.SetActive(false);
    }

    internal void Show(Sprite sprite, Vector2 position, Vector2 size, Color color, int orientation, bool flipped)
    {
        var next = (sprite.ReferenceKey(), size, orientation, flipped);
        if (pose != next)
        {
            image.sprite = sprite;
            rect.sizeDelta = size;
            WorkroomItemSprite.Pose(image, orientation, flipped, size);
            pose = next;
        }
        if (tint != color) { image.color = color; tint = color; }
        rect.anchoredPosition = position;
        if (keepInFront && rect.GetSiblingIndex() != rect.parent.childCount - 1) rect.SetAsLastSibling();
        if (!Root.activeSelf) Root.SetActive(true);
    }

    internal void Hide() => OwnedUiCleanup.Deactivate(Root);
}

internal static class WorkroomItemSprite
{
    // The outer rect owns global grid dimensions. Rotate an inner rect with
    // local dimensions, matching native R(orientation * 90) * FlipLocalX.
    internal static void Pose(Image image, int orientation, bool flipped, Vector2 size)
    {
        var rect = UiElements.Rect(image.gameObject);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
        rect.anchoredPosition = Vector2.zero;
        var pose = WorkroomViewLayout.Pose(size.x, size.y, orientation, flipped);
        rect.sizeDelta = new Vector2(pose.Width, pose.Height);
        rect.localScale = new Vector3(pose.ScaleX, 1, 1);
        rect.localEulerAngles = new Vector3(0, 0, pose.Rotation);
        image.enabled = UiElements.Alive(image.sprite);
    }
}
