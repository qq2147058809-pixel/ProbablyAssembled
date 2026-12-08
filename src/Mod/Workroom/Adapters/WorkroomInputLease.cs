#nullable disable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PCExpansion;

// One Driver owns the exact native flags it changed, including failed restores.
internal sealed class WorkroomInputLease
{
    private readonly WorkroomDriver owner;
    internal WorkroomInputLease(WorkroomDriver owner) => this.owner = owner;
    private bool ownsNavigation, regionIsolated;
    private bool previousNavigation;
    private EventSystem capturedEvents, navigationEvents;
    private PlayerStore capturedStore;
    private EmporiumEntry capturedEntry;
    private string capturedRun;
    private int capturedSlot;
    private readonly NativeFlagLease controls = new(), hitTargets = new();
    private readonly HashSet<UiReference> shopRoots = new();
    private readonly HashSet<UiReference> shopWindows = new(), shopInventories = new(), shopFixtures = new();
    private long refreshAt, discoverAt, interactionNoticeAt;
    internal bool LeaseHeld => capturedEvents != null || controls.Held || hitTargets.Held;
    internal bool SameStore()
    {
        if (capturedStore == null || !OwnedUiCleanup.IsAlive(capturedEntry)) return false;
        var store = NativeGameAccess.ExistingStore;
        var entry = EmporiumEntry.Instance;
        return ReferenceEquals(store, capturedStore) && store.runID == capturedRun && store.saveSlotId == capturedSlot &&
            entry != null && entry.ReferenceKey() == capturedEntry.ReferenceKey();
    }

    internal void Acquire(EventSystem events)
    {
        if (LeaseHeld || !NativeUiHooks.Ready || !WorkroomNativeContext.EventsReady(events) || InputActionManager.current == null ||
            StoreUIManager.Instance == null) throw new InvalidOperationException("工作间输入接入未就绪。");
        if (!float.IsFinite(Time.timeScale) || Time.timeScale <= 0)
            throw new InvalidOperationException("当前游戏处于暂停或切换中。");
        capturedStore = WorkroomNativeContext.ExistingStore();
        capturedEntry = EmporiumEntry.Instance;
        if (capturedStore == null || !UiElements.Alive(capturedEntry))
            throw new InvalidOperationException("店铺对象未就绪。");
        capturedRun = capturedStore.runID;
        capturedSlot = capturedStore.saveSlotId;
        capturedEvents = events;
        controls.RestoreContext = hitTargets.RestoreContext = SameStore;
        refreshAt = discoverAt = 0;
        // The Driver owns cleanup after any failure, including setters that mutate then throw.
        ClearStoreHighlights("acquire");
        CaptureControl(capturedEntry);
        CaptureControl(StoreUIManager.Instance);
        CaptureStoreObjects();
        if (SameStore()) controls.Suspend();
        SetSharedInputBlocked(true);
        events.SetSelectedGameObject(null);
    }

    private void CaptureControl(Behaviour control)
    {
        if (!UiElements.Alive(control)) return;
        CaptureFlag(controls, control, target => target.enabled, (target, value) => target.enabled = value);
    }

    private long highlightWarnAt;
    private void ClearStoreHighlights(string phase)
    {
        try
        {
            if (!SameStore()) return;
            var seen = new HashSet<UiReference>();
            var pools = 0; var visible = 0; var remaining = 0; var skipped = 0;
            foreach (var inventory in new GameInventory[] { capturedStore.Native().gridInv, capturedEntry.invElement })
            {
                if (inventory == null || !seen.Add(inventory.ReferenceKey())) continue;
                try
                {
                    var grid = inventory.As<GameGridInventory>();
                    var scrolling = grid == null ? inventory.As<GameGridScrollableInventory>() : null;
                    var handler = grid != null ? grid.handler : scrolling?.handler;
                    var background = grid != null ? grid.Native().background : scrolling?.Native().background;
                    var nodes = grid != null ? grid.Native().highlightSquares : scrolling?.Native().highlightSquares;
                    if (!OwnedUiCleanup.IsAlive(handler) || !OwnedUiCleanup.IsAlive(background) || nodes == null)
                    { skipped++; continue; }
                    var valid = true; var before = 0;
                    for (var i = 0; i < nodes.Count; i++)
                    {
                        var node = nodes[i];
                        if (!OwnedUiCleanup.IsAlive(node) || !OwnedUiCleanup.IsAlive(node.image))
                        { valid = false; break; }
                        if (node.image.enabled) before++;
                    }
                    if (!valid) { skipped++; continue; }
                    // The concrete native functions only disable this pool's
                    // Images; they do not change items, positions or selection.
                    if (grid != null) grid.ClearHighlight();
                    else scrolling.ClearHighlight();
                    pools++; visible += before;
                    for (var i = 0; i < nodes.Count; i++)
                        if (OwnedUiCleanup.IsAlive(nodes[i]) && OwnedUiCleanup.IsAlive(nodes[i].image) && nodes[i].image.enabled)
                            remaining++;
                }
                catch (Exception ex)
                {
                    skipped++;
                    if (NativeGameAccess.Clock >= highlightWarnAt)
                    {
                        highlightWarnAt = NativeGameAccess.Clock + 5000;
                        Core.Log?.Warning("[工作间高亮] skipped; phase=" + phase + "; " + ex.Message);
                    }
                }
            }
            Core.Debug("[工作间高亮] phase=" + phase + "; pools=" + pools + "; visible=" + visible +
                "; remaining=" + remaining + "; skipped=" + skipped);
        }
        catch (Exception ex)
        {
            // A cosmetic cleanup must not turn into an input recovery loop.
            if (NativeGameAccess.Clock < highlightWarnAt) return;
            highlightWarnAt = NativeGameAccess.Clock + 5000;
            Core.Log?.Warning("[工作间高亮] unavailable; phase=" + phase + "; " + ex.Message);
        }
    }

    private void CaptureStoreObjects()
    {
        var ui = StoreUIManager.Instance;
        var commonWindowRoot = RenderHandler.current?.windowRoot;
        if (!OwnedUiCleanup.IsAlive(commonWindowRoot))
            throw new InvalidOperationException("原版窗口根未就绪。");
        // Refresh ownership from current roots; old leased flags remain held
        // for restoration but do not grant ownership to a reused native pointer.
        var now = NativeGameAccess.Clock;
        var full = now >= discoverAt;
        passRoots.Clear();
        scanNodes.Clear();
        visitedGraph.Clear();
        if (full)
        {
            dirtyObjects.Clear();
            shopRoots.Clear(); shopWindows.Clear(); shopInventories.Clear(); shopFixtures.Clear();
        }
        // SetActive(false) stops native coroutines. In particular the shutter's
        // OpenShutter timer must reach its unlock callback after a workroom visit.
        // The workroom's opaque Overlay covers the shop. Lease only hit targets;
        // native renderers/canvases/graphics keep their own live display state.
        void Track(GameObject node)
        {
            if (!OwnedUiCleanup.IsAlive(node)) return;
            // A shop field can name an ancestor of the common native canvas.
            // Lease the owned window/item nodes below it, never that shared root.
            if (commonWindowRoot.transform.IsChildOf(node.transform)) return;
            shopRoots.Add(node.transform.ReferenceKey());
            foreach (var raycaster in node.GetComponentsInChildren<BaseRaycaster>(true))
                CaptureFlag(hitTargets, raycaster, target => target.enabled, (target, value) => target.enabled = value);
            foreach (var graphic in node.GetComponentsInChildren<Graphic>(true))
                CaptureFlag(hitTargets, graphic, target => target.raycastTarget, (target, value) => target.raycastTarget = value, 1);
            foreach (var collider in node.GetComponentsInChildren<Collider>(true))
                CaptureFlag(hitTargets, collider, target => target.enabled, (target, value) => target.enabled = value);
            foreach (var collider in node.GetComponentsInChildren<Collider2D>(true))
                CaptureFlag(hitTargets, collider, target => target.enabled, (target, value) => target.enabled = value);
        }

        void QueueRoot(GameObject node)
        {
            if (!OwnedUiCleanup.IsAlive(node) || commonWindowRoot.transform.IsChildOf(node.transform)) return;
            var key = node.transform.ReferenceKey();
            if (!passRoots.Add(key)) return;
            shopRoots.Add(key); // Ownership includes nested roots even when their component walk is covered.
            scanNodes.Add(node);
        }
        if (full)
        {
            QueueRoot(capturedEntry.storePhysical);
            QueueRoot(capturedEntry.storeInteractables);
            QueueRoot(ui.worldInteractCanvas);
            QueueRoot(ui.clientGameObjectParent);
            QueueRoot(ui.clientCounter);
            QueueRoot(ui.pcScreenObject);
            QueueRoot(ui.paperUICanvasObject);
            QueueRoot(ui.arm);
            QueueRoot(ui.body);
            QueueRoot(ui.controlHintOverlay);
            if (ui.primaryCanvas != null) QueueRoot(ui.primaryCanvas.gameObject);
            if (ui.secondaryCanvas != null) QueueRoot(ui.secondaryCanvas.gameObject);
            if (ui.additionalCanvas != null) QueueRoot(ui.additionalCanvas.gameObject);
            // These closed inventory windows need explicit ownership too. They can
            // live outside the physical shop hierarchy and open via independent clicks.
            // Start only from concrete scene fixtures and native shop inventories.
            // Their content/examine windows are separately parented to windowRoot.
            foreach (var window in new[] { capturedEntry.docInvWindow, capturedEntry.invWindow,
                capturedEntry.showcaseWindow, capturedEntry.trashInvWindow, capturedEntry.drainInvWindow,
                capturedEntry.frontInvWindow, capturedEntry.backInvWindow, capturedEntry.bazarLeftInvWindow,
                capturedEntry.hiddenWindow, capturedEntry.faucetWindow, capturedEntry.cassettePlayerWindow,
                capturedEntry.vendingMachineWindow, capturedEntry.vendingFountainWindow,
                capturedEntry.hirelingWindow, capturedEntry.responseWindow, capturedEntry.responseWindowClosable,
                capturedEntry.afterhourWindow }) TrackGraph(window);
            foreach (var inventory in new GameInventory[] { capturedStore.Native().gridInv, capturedEntry.invElement,
                capturedEntry.showcaseElement, capturedEntry.docInvElement, capturedEntry.trashInvElement,
                capturedEntry.swapBufferElement, capturedEntry.drainInvElement, capturedEntry.frontInvinvElement,
                capturedEntry.backInvinvElement, capturedEntry.backInvinvElementCounter,
                capturedEntry.bazarLeftinvElement, capturedEntry.hiddenElement, capturedEntry.faucetElement,
                capturedEntry.cassettePlayerElement, capturedEntry.vendingMachineElement,
                capturedEntry.vendingFountainElement, capturedEntry.soldElement, capturedEntry.trashcanInvElement,
                capturedEntry.hirelingInv, capturedEntry.responseInventory, capturedEntry.responseInventoryClosable,
                capturedEntry.afterhourInventory, capturedEntry.afterhourPocketSlotInvLeft,
                capturedEntry.afterhourPocketSlotInvBackpack, capturedEntry.afterhourPocketSlotInvRight }) TrackGraph(inventory);
            // The Mono property is a normal getter; there is no shared IL2CPP body.
            foreach (var fixture in new[] { capturedEntry.dossier, capturedEntry.trashcan, capturedEntry.drain,
                capturedEntry.faucet, capturedEntry.cassettePlayer })
            {
                if (fixture == null) continue;
                var element = fixture.As<GameItemElement>();
                if (element != null && element.IsDestroyed()) continue;
                shopFixtures.Add(fixture.ReferenceKey());
                TrackGraph(fixture);
            }
        }
        else
        {
            var changed = new List<UiReference>(dirtyObjects);
            dirtyObjects.Clear();
            foreach (var key in changed)
            {
                if (key.Value is GameInventory inventory && shopInventories.Contains(key)) TrackGraph(inventory);
                else if (key.Value is PixelWindow window && IsShopWindow(window)) TrackGraph(window);
            }
        }

        void TrackGraph(object node)
        {
            if (node == null || !visitedGraph.Add(node.ReferenceKey())) return;
            var item = node.As<GameItem>();
            if (item != null)
            {
                var element = item.As<GameItemElement>();
                if (element != null)
                {
                    if (element.IsDestroyed()) return;
                    if (OwnedUiCleanup.IsAlive(element.handler)) QueueRoot(element.handler.gameObject);
                }
                TrackGraph(item.contentWindow);
                TrackGraph(item.examineWindow);
            }
            var inventory = node.As<GameInventory>();
            if (inventory != null)
            {
                shopInventories.Add(inventory.ReferenceKey());
                WatchInventory(inventory);
            }
            var window = node.As<PixelWindow>();
            if (window != null)
            {
                if (!OwnedUiCleanup.IsAlive(window.handler)) return;
                TrackWindow(window);
            }
            // Native Mono graph interfaces retain ordinary reference identity.
            var children = node.As<GraphNodeStorage>()?.children;
            if (children != null)
                for (var i = 0; i < children.Count; i++) TrackGraph(children[i]);
        }

        void TrackWindow(PixelWindow window)
        {
            var root = window?.handler;
            if (!OwnedUiCleanup.IsAlive(root)) return;
            shopWindows.Add(window.ReferenceKey());
            QueueRoot(root.gameObject);
            // Mono canMove is readonly construction data. Protect this owned
            // root through native input gates rather than rewriting that flag.
        }

        // Capture existing window hit targets without Hide/Close or moving items.
        // Leave the common window canvas alive for future workroom inventories.
        var windows = full ? WindowsHandler.current?.visibleWindows : null;
        if (windows != null)
            for (var i = 0; i < windows.Count; i++)
            {
                var window = windows[i];
                var root = window?.handler;
                if (UiElements.Alive(root))
                {
                    // Custom workroom panels use their own GameObjects/Canvas,
                    // never native PixelWindows; don't acquire unrelated globals.
                    if (!IsShopWindow(window)) continue;
                    TrackGraph(window);
                }
            }
        // Consider the complete set first: a child can be discovered before its window.
        // The shared warehouse binds this captured GameObject callback on the compiled assembly.
        Action<GameObject> trackRoot = Track;
        foreach (var node in scanNodes)
        {
            var parent = node.transform.parent;
            while (parent != null && !passRoots.Contains(parent.ReferenceKey())) parent = parent.parent;
            if (parent == null) trackRoot(node);
        }
        scanNodes.Clear();
        visitedGraph.Clear();
        passRoots.Clear();
        if (full)
        {
            ForgetRemovedInventories();
            discoverAt = now + 1000;
        }
        // A display-only node need not have a leased hit target. Validate current
        // inventory ownership instead of a count that includes older leases.
        if (!shopInventories.Contains(capturedStore.Native().gridInv.ReferenceKey()))
            throw new InvalidOperationException("未找到可隔离的店铺主库存。");
    }

    private readonly HashSet<UiReference> dirtyObjects = new(), passRoots = new(), visitedGraph = new();
    private readonly List<GameObject> scanNodes = new();
    private readonly List<GameInventory> subscriptions = new();
    private readonly HashSet<UiReference> subscribed = new();

    private static void CaptureFlag<T>(NativeFlagLease lease, T target, Func<T, bool> read, Action<T, bool> write,
        int property = 0) where T : UnityEngine.Object
    {
        var key = target.ReferenceKey();
        if (!lease.Contains(key, property)) RegisterFlag(lease, key, target, read, write, property);
    }

    // Keep the captured delegates in the new-registration path of the compiled assembly.
    private static void RegisterFlag<T>(NativeFlagLease lease, UiReference key, T target, Func<T, bool> read,
        Action<T, bool> write, int property) where T : UnityEngine.Object =>
        lease.AddNew(key, () => read(target), value => write(target, value), () => OwnedUiCleanup.IsAlive(target), property);

    private void InventoryChanged(GameItem item, GameInventory inventory, SlotMarker slot) =>
        dirtyObjects.Add(inventory.ReferenceKey());

    internal void WindowOpened(PixelWindow window)
    {
        if (regionIsolated) dirtyObjects.Add(window.ReferenceKey());
    }

    private void WatchInventory(GameInventory inventory)
    {
        if (!subscribed.Add(inventory.ReferenceKey())) return;
        subscriptions.Add(inventory);
        inventory.onSlotAddItemEndFunc += InventoryChanged;
        inventory.onSlotRemoveItemEndFunc += InventoryChanged;
    }

    private void ForgetRemovedInventories()
    {
        for (var i = subscriptions.Count - 1; i >= 0; i--)
        {
            var inventory = subscriptions[i];
            if (shopInventories.Contains(inventory.ReferenceKey())) continue;
            inventory.onSlotAddItemEndFunc -= InventoryChanged;
            inventory.onSlotRemoveItemEndFunc -= InventoryChanged;
            subscribed.Remove(inventory.ReferenceKey());
            subscriptions.RemoveAt(i);
        }
    }

    internal void SetRegionVisible(bool inside)
    {
        if (!LeaseHeld || !SameStore()) throw new InvalidOperationException("工作间店铺上下文已失效。");
        if (inside == regionIsolated)
        {
            if (inside) MaintainRegionIsolation();
            return;
        }
        if (inside) hitTargets.Suspend();
        else
        {
            hitTargets.Restore();
            ClearStoreHighlights("reveal");
        }
        regionIsolated = inside;
        refreshAt = 0;
        Core.Debug(inside ? "[工作间遮盖] mode=opaque-overlay; native-visual-leases=none; hit-flags=" + hitTargets.Count :
            "[工作间遮盖] Overlay即将退出；店铺命中已恢复，等待出口输入释放。");
    }

    private void MaintainRegionIsolation()
    {
        var now = NativeGameAccess.Clock;
        if (now < refreshAt) return;
        refreshAt = now + 250;
        if (now >= discoverAt || dirtyObjects.Count != 0) CaptureStoreObjects();
        // Native coroutines may enable a formerly disabled target while away.
        // Remember that requested state for exit, then suspend it again.
        hitTargets.Suspend();
        controls.Suspend();
    }

    private bool IsShopTransform(Transform target)
    {
        if (!OwnedUiCleanup.IsAlive(target)) return false;
        for (var parent = target; OwnedUiCleanup.IsAlive(parent); parent = parent.parent)
            if (shopRoots.Contains(parent.ReferenceKey())) return true;
        return false;
    }

    private bool IsShopWindow(PixelWindow window, HashSet<UiReference> seen = null)
    {
        if (window == null || !OwnedUiCleanup.IsAlive(window.handler)) return false;
        if (shopWindows.Contains(window.ReferenceKey()) || IsShopTransform(window.handler.transform)) return true;
        seen ??= new HashSet<UiReference>();
        if (!seen.Add(window.ReferenceKey())) return false;
        var parents = window.parentItems;
        if (parents != null)
            for (var i = 0; i < parents.Count; i++)
                if (IsShopItem(parents[i], seen)) return true;
        return false;
    }

    private bool IsShopItem(GameItem item, HashSet<UiReference> seen = null)
    {
        if (item == null) return false;
        var element = item.As<GameItemElement>();
        if (element != null && element.IsDestroyed()) return false;
        if (shopFixtures.Contains(item.ReferenceKey())) return true;
        if (element != null && OwnedUiCleanup.IsAlive(element.handler) && IsShopTransform(element.handler.transform)) return true;
        seen ??= new HashSet<UiReference>();
        if (!seen.Add(item.ReferenceKey())) return false;
        var inventory = item.parentInventory;
        if (inventory == null) return false;
        if (shopInventories.Contains(inventory.ReferenceKey())) return true;
        var parent = inventory.parent;
        if (parent == null) return false;
        var parentItem = parent.As<GameItem>();
        if (parentItem != null) return IsShopItem(parentItem, seen);
        return IsShopWindow(parent.As<PixelWindow>(), seen);
    }

    internal bool AllowShopItem(GameItem item)
    {
        if (!owner.IsolatesStoreRegion) return true;
        try
        {
            if (!IsolationContextReady()) return false;
            if (!IsShopItem(item)) return true;
            NoteBlockedInteraction("item=" + item.identifier);
            return false;
        }
        catch (Exception ex)
        {
            // A failed read does not grant ownership to the unknown object.
            NoteBlockedInteraction("item-read: " + ex.Message);
            return false;
        }
    }

    internal bool OwnsMousePress(System.Collections.Generic.ISet<KeyCode> keys)
    {
        if (keys == null || !owner.OwnsPanelMouse) return false;
        var values = keys.As<System.Collections.Generic.ICollection<KeyCode>>();
        for (var key = KeyCode.Mouse0; key <= KeyCode.Mouse6; key++)
            if (values.Contains(key)) return true;
        return false;
    }

    internal bool AllowShopItemPress(System.Collections.Generic.ISet<KeyCode> keys)
    {
        // The native manager inlines UpdatePress; concrete handlers must also
        // reject presses owned by our UI while retaining their release tails.
        if (owner.OwnsTextInput || OwnsMousePress(keys)) return false;
        if (!owner.IsolatesStoreRegion) return true;
        try
        {
            if (!IsolationContextReady()) return false;
            return AllowShopItem(RenderHandler.RaycastElement<GameItemElement>(Input.mousePosition, null));
        }
        catch (Exception ex)
        {
            NoteBlockedInteraction("item-hit-read: " + ex.Message);
            return false;
        }
    }

    internal bool AllowShopInteraction(Component target)
    {
        if (!owner.IsolatesStoreRegion) return true;
        try
        {
            if (!IsolationContextReady()) return false;
            if (!OwnedUiCleanup.IsAlive(target) || !IsShopTransform(target.transform)) return true;
            NoteBlockedInteraction(target.gameObject.name);
            return false;
        }
        catch (Exception ex)
        {
            NoteBlockedInteraction("target-read: " + ex.Message);
            return false;
        }
    }

    internal bool AllowShopWindow(PixelWindow window)
    {
        if (!owner.IsolatesStoreRegion) return true;
        try
        {
            if (!IsolationContextReady()) return false;
            var root = window?.handler;
            if (!IsShopWindow(window)) return true;
            NoteBlockedInteraction(root.gameObject.name);
            return false;
        }
        catch (Exception ex)
        {
            NoteBlockedInteraction("window-read: " + ex.Message);
            return false;
        }
    }

    // Called only within the initiation gates' try/catch. While cleanup still
    // protects the region, a replaced/unknown session must not reopen its input.
    private bool IsolationContextReady()
    {
        if (SameStore()) return true;
        NoteBlockedInteraction("context-unavailable: 等待店铺上下文恢复或区域释放");
        return false;
    }

    private void NoteBlockedInteraction(string target)
    {
        if (NativeGameAccess.Clock < interactionNoticeAt) return;
        interactionNoticeAt = NativeGameAccess.Clock + 2000;
        Core.Debug("[工作间隔离] 已拦截店铺交互：" + target);
    }

    internal void SetSharedInputBlocked(bool blocked)
    {
        var events = capturedEvents ?? EventSystem.current;
        if (!UiElements.Alive(events)) return;
        if (blocked && !ownsNavigation)
        {
            navigationEvents = events;
            previousNavigation = events.sendNavigationEvents;
            ownsNavigation = true;
            events.sendNavigationEvents = false;
            events.SetSelectedGameObject(null);
        }
        else if (!blocked) ReleaseNavigation();
    }

    private void ReleaseNavigation()
    {
        if (!ownsNavigation) return;
        if (OwnedUiCleanup.IsAlive(navigationEvents))
        {
            var events = EventSystem.current;
            if (events != null && events.ReferenceKey() == navigationEvents.ReferenceKey()) events.SetSelectedGameObject(null);
            if (!navigationEvents.sendNavigationEvents) navigationEvents.sendNavigationEvents = previousNavigation;
        }
        ownsNavigation = false;
        navigationEvents = null;
    }

    internal bool SameEvents(EventSystem events) =>
        (capturedEvents == null || (events != null && events.ReferenceKey() == capturedEvents.ReferenceKey())) &&
        (navigationEvents == null || (events != null && events.ReferenceKey() == navigationEvents.ReferenceKey()));

    internal void Release()
    {
        var cleanup = new OwnedUiCleanup();
        cleanup.Run("lease.hitTargets", () =>
        {
            hitTargets.Restore();
            // Preserve the existing exit cleanup without restoring snapshots
            // of highlight Image.enabled or other transient display state.
            ClearStoreHighlights("restore");
        });
        cleanup.Run("lease.controls", controls.Restore);
        cleanup.Run("lease.navigation", ReleaseNavigation);
        cleanup.ThrowIfFailed();
        hitTargets.Clear(); controls.Clear(); shopRoots.Clear();
        shopWindows.Clear(); shopInventories.Clear(); shopFixtures.Clear();
        ForgetRemovedInventories();
        dirtyObjects.Clear(); visitedGraph.Clear(); scanNodes.Clear(); passRoots.Clear();
        capturedEvents = null; capturedStore = null; capturedEntry = null; capturedRun = null;
        capturedSlot = 0; regionIsolated = false; refreshAt = discoverAt = 0;
    }
}
