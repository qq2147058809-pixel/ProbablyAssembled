#nullable disable
using System;
using PCExpansion.Presentation.Workroom;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PCExpansion;

/// <summary>正式工作间底图、固定出口及共用子面板；店内贴图钥匙提供入口。</summary>
internal sealed class WorkroomView : IDisposable
{
    private const float Width = 1280, Height = 720;
    private const int RoomOrder = 32600, BlackOrder = 32700;
    // The wall patch left of the pegboard leaves the tabletop free for handling parts.
    private static readonly Rect ServerKeyRect = new(426, 180, 54, 70);
    private static readonly Rect CollectionKeyRect = new(308, 250, 45, 63);
    private static readonly Rect AudioSpeakerRect = new(860, 298, 40, 48);
    private static readonly Color BackdropColor = new(.10f, .13f, .14f, 1);
    private Canvas noticeCanvas, roomCanvas, blackCanvas;
    private ShopEntrySurface shopSurface;
    private GameObject noticeSpace, roomSpace, shopSpace, hint, retryDeskGrant;
    private (Rect Notice, int Width, int Height)? fittedSurfaces;
    private GameObject shopCrate;
    private ShopEntryButton shopEntry;
    private GameObject exitEntry, serverEntry, collectionEntry, audioSpeaker;
    private readonly Dictionary<WorkroomPanels.Kind, GameObject> roomEntries = new();
    private EntryOutlineView entryHover;
    private readonly WorkroomDriver owner;
    private readonly WorkroomUiState uiState;
    private readonly WorkroomUiContext context;
    private readonly WorkroomPanels panels;
    internal WorkroomView(WorkroomDriver owner)
    {
        this.owner = owner; uiState = owner.UiState; context = owner.UiContext;
        uiState.BeginView(context);
        panels = new WorkroomPanels(owner);
    }
    private GameObject Button(Canvas canvas, Transform parent, string name, Color color, Action action) =>
        UiElements.Button(canvas, parent, name, color, context.Bind(action));
    private Image backdrop, black;
    private TextMeshProUGUI hintText;
    private TMP_FontAsset font;
    private long hintUntil;
    private long lastRoomMessageUntil;
    private string lastRoomMessage, lastStorageFault;

    internal static Rect WorkbenchRect(WorkroomPanels.Kind kind)
    {
        var frame = WorkroomViewLayout.Workbench((int)kind);
        return new Rect(frame.X, frame.Y, frame.Width, frame.Height);
    }
    private WorkroomInventoryUi inventory;
    private Action exitRoom, enterServerRoom, enterCollection;
    private bool roomBuilt;
    private bool storagePointerOwned;
    private int storagePointerFrame = -1, storageNeutralFrames;

    internal bool RoomBuilt => roomBuilt;
    internal bool Alive => UiElements.Alive(noticeCanvas) && UiElements.Alive(roomCanvas) &&
        UiElements.Alive(blackCanvas) && UiElements.Alive(shopSurface?.Root) &&
        panels.Alive && (!roomBuilt || (entryHover?.Alive ?? false)) &&
        (!roomBuilt || UiElements.Alive(backdrop) && UiElements.Alive(audioSpeaker) && UiElements.Alive(collectionEntry));
    internal bool BlocksPanelInput => panels.BlocksInput || (inventory?.SortInputHeld ?? false);
    internal bool HasOpenPanels => panels.PreviewOpen;
    internal bool OwnsTextInput => panels.OwnsTextInput;
    internal bool IsDragging => (shopEntry?.IsDragging ?? false) || panels.IsDragging || (inventory?.IsDragging ?? false);
    internal bool HasRoomSelection => inventory?.HasSelection ?? false;
    internal bool OwnsMousePress
    {
        get
        {
            SampleStoragePointer();
            return storagePointerOwned || panels.OwnsMousePress || ((inventory?.OwnsMousePress ?? false) && !OverServiceWindow(BatchServiceWorkroomHost.HostedWindow)) || HitShopStorage(Input.mousePosition);
        }
    }

    private void SampleStoragePointer()
    {
        if (storagePointerFrame == Time.frameCount) return;
        storagePointerFrame = Time.frameCount;
        if (Input.GetMouseButtonDown(0) && HitShopStorage(Input.mousePosition))
        { storagePointerOwned = true; storageNeutralFrames = 0; }
        if (!storagePointerOwned) return;
        var neutral = !Input.GetMouseButton(0) && !Input.GetMouseButtonDown(0) && !Input.GetMouseButtonUp(0);
        storageNeutralFrames = neutral ? storageNeutralFrames + 1 : 0;
        if (storageNeutralFrames < 2) return;
        storagePointerOwned = false;
        Core.Debug("[工作间箱入口] pointer=released; frame=" + Time.frameCount);
    }
    internal bool OwnsScroll => panels.OwnsScroll;
    private static bool OverServiceWindow(PixelWindow window) => window != null &&
        RectTransformUtility.RectangleContainsScreenPoint(window.rectTransform, Input.mousePosition, null);
    private int serviceEscapeFrame = -1;
    internal bool OwnsEscape => BatchServiceWorkroomHost.HostedWindow != null || serviceEscapeFrame == Time.frameCount ||
        (inventory?.OwnsEscape ?? false) || panels.OwnsEscape;

    internal void ShowRoomServiceWindow(PixelWindow window)
    {
        // Parent this fixed table window to the room overlay. Native floating windows use
        // a camera canvas in letterboxed games, which sits behind the opaque room.
        var rect = window.rectTransform;
        rect.SetParent(roomCanvas.transform, false);
        rect.SetAsLastSibling();
        rect.anchorMin = rect.anchorMax = new Vector2(.5f, .5f);
        rect.pivot = new Vector2(0f, 1f);
        rect.sizeDelta = new Vector2(window.widthPixels, window.heightPixels);
        var scale = Mathf.Min(RenderHandler.current.windowUICanvas.scaleFactor,
            Mathf.Min(Screen.width / (float)window.widthPixels, Screen.height / (float)window.heightPixels));
        rect.localScale = new Vector3(scale, scale, 1);
        rect.anchoredPosition = new Vector2(-window.widthPixels * scale / 2, window.heightPixels * scale / 2);
    }
    internal bool HitStorageWindow(Vector2 point) => panels.HitWindow(point);
    internal bool HitShopStorage(Vector2 point)
    {
        if (panels.HitWindow(point)) return panels.HitStorage(point);
        if (!ShopCrateContains(point)) return false;
        var target = UiPointer.Target();
        return target != null && (target.ReferenceKey() == shopCrate.ReferenceKey() || target.transform.IsChildOf(shopCrate.transform));
    }

    // The dragged item can cover the pointer, but an inventory window above
    // the crate still owns the drop. Skip only the active drag visuals and
    // use the first remaining EventSystem hit, as the click path does.
    internal bool HitShopStorageDrop(Vector2 point)
    {
        if (panels.HitWindow(point)) return panels.HitStorage(point);
        if (!ShopCrateContains(point)) return false;
        var events = EventSystem.current;
        if (!OwnedUiCleanup.IsAlive(events) || !events.isActiveAndEnabled) return false;
        var data = new PointerEventData(events) { position = point };
        var hits = new System.Collections.Generic.List<RaycastResult>();
        events.RaycastAll(data, hits);
        for (var i = 0; i < hits.Count; i++)
        {
            var target = hits[i].gameObject;
            if (!OwnedUiCleanup.IsAlive(target) || ActiveDragVisual(target)) continue;
            return target.ReferenceKey() == shopCrate.ReferenceKey() || target.transform.IsChildOf(shopCrate.transform);
        }
        return false;
    }

    private static bool ActiveDragVisual(GameObject target)
    {
        static bool Contains(GameObject hit, RectTransform rect) =>
            OwnedUiCleanup.IsAlive(rect) && hit.transform.IsChildOf(rect);
        var drag = ItemMouseDragHandler.current;
        // Native single drag draws a separate fakeMiddle subtree beside the real item.
        if (drag != null && drag.Native().isDragging && drag.Native().currentItem != null && !drag.Native().currentItem.IsDestroyed() &&
            (Contains(target, drag.Native().currentItem.rectTransform) ||
             Contains(target, drag.Native().currentItem.fakeMiddle?.rectTransform))) return true;
        var group = ItemMultiSelectHandler.current;
        if (group == null || (int)group.Native().state != 5 || group.Native().selectedItems == null) return false;
        foreach (var item in group.Native().selectedItems)
            if (item != null && !item.IsDestroyed() && Contains(target, item.rectTransform)) return true;
        return false;
    }

    private bool ShopCrateContains(Vector2 point)
    {
        if (!UiElements.Alive(shopCrate) || !shopCrate.activeInHierarchy) return false;
        var camera = shopSurface.Canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : shopSurface.Canvas.worldCamera;
        return RectTransformUtility.RectangleContainsScreenPoint(UiElements.Rect(shopCrate), point, camera);
    }
    internal void OpenPanel(WorkroomPanels.Kind kind, bool inRoom) => panels.Open(kind, inRoom);
    internal void ShowProductionPicker(ProductionCycleDashboard dashboard) => panels.ShowProductionPicker(dashboard);
    internal void OpenBatchService(BatchServiceDashboard dashboard) => panels.OpenBatchService(dashboard);
    internal void ReleaseItemInfo() => inventory?.Cancel();

    internal void Build(Action exit, Action enterServerRoom, Action enterCollection)
    {
        exitRoom = exit;
        this.enterServerRoom = enterServerRoom;
        this.enterCollection = enterCollection;
        var labels = new[] { "title", "exit", "bench", "transit", "placeholder", "busy", "unavailable" };
        var texts = new List<string>();
        foreach (var label in labels) texts.Add(Text(label));
        texts.Add(LanguageText.Get("serverroom.m1.entry"));
        texts.Add(LanguageText.Get("collection.ui.title"));
        texts.Add(LanguageText.Get("quest.desk.retry_transfer"));
        foreach (var key in new[] { "title", "storage", "components", "motherboard", "case", "inventory" })
            texts.Add(LanguageText.Get("workroom.layout." + key));
        font = UiFonts.Require((texts[0]) + (string.Join("", texts)));
        noticeCanvas = UiElements.NewCanvas("PCExpansion.WorkroomNotice", 31010);
        context.Attach(noticeCanvas);
        noticeSpace = Space(noticeCanvas.transform, "NoticeReference");
        hint = Box(noticeSpace.transform, "KeyHint", 420, 640,
            440, 44, OperationNotices.Background);
        hintText = UiElements.Text(hint.transform, "Hint", Text("busy"), font, 15);
        UiElements.Stretch(hintText.gameObject);
        OperationNotices.Style(hint, hintText);
        hint.SetActive(false);
        retryDeskGrant = Button(noticeCanvas, noticeSpace.transform, "RetryDeskGrant",
            new Color(.20f, .29f, .31f, 1), () =>
            {
                if (owner.StoryTransfers.NeedsGrantRetry && !owner.AudioSettings.BlocksInput &&
                    Time.timeScale > 0 && !Interactable.isPaused) owner.RetryPendingDeskGrant();
            });
        UiElements.Place(retryDeskGrant, 470, 580, 340, 48);
        var retryLabel = UiElements.Text(retryDeskGrant.transform, "Label",
            LanguageText.Get("quest.desk.retry_transfer"), font, 18);
        retryLabel.alignment = TextAlignmentOptions.Center;
        UiElements.Stretch(retryLabel.gameObject);
        retryDeskGrant.SetActive(false);

        roomCanvas = UiElements.NewCanvas("PCExpansion.WorkroomRegion", RoomOrder);
        context.Attach(roomCanvas);
        // The empty room root also receives the shop crate's shared outline layer.
        // Room art, workbenches and inventory are built only on the first entry.
        roomSpace = Space(roomCanvas.transform, "RoomReference");
        roomCanvas.gameObject.SetActive(false);

        // The native rear layer puts entries above fixed inventories and behind dialogue.
        shopSurface = new ShopEntrySurface(context, "PCExpansion.ShopStorageEntry");
        shopSpace = shopSurface.Reference;
        shopEntry = new ShopEntryButton(context, shopSpace.transform, "Storage",
            UiSurfaceAssets.Artwork("workroom_storage_chest"), new Rect(921, 594, 142, 109),
            LanguageText.Get("workroom.shop.storage_tooltip"), RequestShopStorageAtPointer,
            () => owner.ShopEntryVisible && !owner.BlocksNativeInput && !IsDragging &&
                !WorkroomNativeContext.PendingGesture(), shopSurface.Hover);
        shopCrate = shopEntry.Root;
        shopSurface.Root.SetActive(false);

        blackCanvas = UiElements.NewCanvas("PCExpansion.WorkroomBlack", BlackOrder);
        context.Attach(blackCanvas);
        black = UiElements.Image(blackCanvas.transform, "Fade", Color.black, true);
        UiElements.Stretch(black.gameObject);
        blackCanvas.gameObject.SetActive(false);
        entryHover = new EntryOutlineView();
        EnsureOverlay();
    }

    internal void EnsureRoom()
    {
        if (roomBuilt) return;
        // Keep the source view owned by its Driver until construction succeeds;
        // its existing failure cleanup disposes any partially built native objects.
        backdrop = UiElements.Image(roomCanvas.transform, "Backdrop", BackdropColor, true);
        UiElements.Stretch(backdrop.gameObject);
        DrawRoom(exitRoom, enterServerRoom);
        // Silhouettes use the existing 1280x720 layout and sample the original art unchanged.
        AttachRoomHover(exitEntry, new[] { new Vector2(60, 105), new Vector2(297, 105),
            new Vector2(297, 573), new Vector2(60, 573) });
        // Trace the mat's metal rim, excluding its cast shadow. Source art is 1672x941.
        AttachRoomHover(roomEntries[WorkroomPanels.Kind.Components], new[] {
            new Vector2(515.2f, 344.3f), new Vector2(756.4f, 344.3f), new Vector2(758.3f, 345.8f),
            new Vector2(786.2f, 398.6f), new Vector2(786.2f, 402.5f), new Vector2(783.9f, 403.2f),
            new Vector2(489.2f, 403.2f), new Vector2(486.9f, 401.7f), new Vector2(486.9f, 398.6f),
            new Vector2(514.5f, 345.8f) });
        // Trace the metal/PCB edges, including the stand's recesses; exclude the table and cast shadow.
        AttachRoomHover(roomEntries[WorkroomPanels.Kind.Motherboard], new[] {
            new Vector2(914.3f, 299.8f), new Vector2(918.7f, 299.0f), new Vector2(921.0f, 300.3f), new Vector2(923.1f, 294.5f),
            new Vector2(936.0f, 293.8f), new Vector2(939.0f, 296.5f), new Vector2(997.8f, 295.3f), new Vector2(998.7f, 292.6f),
            new Vector2(1002.2f, 291.8f), new Vector2(1002.2f, 291.0f), new Vector2(1017.9f, 290.9f), new Vector2(1019.8f, 295.9f),
            new Vector2(1022.3f, 296.8f), new Vector2(1024.0f, 299.4f), new Vector2(1028.0f, 298.9f), new Vector2(1030.8f, 301.1f),
            new Vector2(1032.5f, 310.0f), new Vector2(1055.8f, 378.5f), new Vector2(1057.4f, 382.0f), new Vector2(1062.0f, 383.0f),
            new Vector2(1061.6f, 391.4f), new Vector2(1063.5f, 394.4f), new Vector2(1063.0f, 395.6f), new Vector2(931.8f, 395.6f),
            new Vector2(905.1f, 363.4f), new Vector2(901.9f, 360.1f), new Vector2(901.5f, 350.7f), new Vector2(907.2f, 347.7f),
            new Vector2(907.6f, 339.0f), new Vector2(909.2f, 337.7f), new Vector2(910.9f, 326.5f), new Vector2(912.1f, 326.5f),
            new Vector2(912.7f, 311.6f), new Vector2(914.1f, 311.0f) });
        AttachRoomHover(roomEntries[WorkroomPanels.Kind.Case], new[] {
            new Vector2(1066.3f, 198.6f), new Vector2(1080.9f, 197.4f), new Vector2(1080.9f, 195.9f), new Vector2(1109.4f, 192.9f),
            new Vector2(1165.6f, 190.1f), new Vector2(1201.1f, 190.9f), new Vector2(1231.6f, 193.2f), new Vector2(1244.7f, 193.6f),
            new Vector2(1244.7f, 388.0f), new Vector2(1242.5f, 391.5f), new Vector2(1183.0f, 400.0f), new Vector2(1178.7f, 400.3f),
            new Vector2(1066.8f, 362.8f) });
        AttachRoomHover(roomEntries[WorkroomPanels.Kind.Storage], new[] { new Vector2(1069, 544),
            new Vector2(1218, 544), new Vector2(1265, 578), new Vector2(1265, 681),
            new Vector2(1088, 680), new Vector2(1069, 639) });
        entryHover.AddRoomSprite(serverEntry, UiSurfaceAssets.Artwork("workroom_wall_server_key"), ServerKeyRect, roomSpace.transform, null);
        entryHover.AddRoomSprite(collectionEntry, UiSurfaceAssets.Artwork("collection_entry_key"), CollectionKeyRect, roomSpace.transform, shopSpace.transform, () => LanguageText.Get("collection.ui.title"));
        entryHover.AddRoomSprite(audioSpeaker, UiSurfaceAssets.Artwork("workroom_audio_speaker"), AudioSpeakerRect, roomSpace.transform, shopSpace.transform, () => LanguageText.Get("audio.speaker_hint"));
        roomBuilt = true;
        EnsureOverlay();
    }

    private void AttachRoomHover(GameObject button, Vector2[] contour) => entryHover.AddRoom(button, contour, roomSpace.transform, null);

    private void RequestShopStorageAtPointer()
    {
        // This callback can survive a native/UI hit behind a transparent part
        // of another panel. Decide ownership again at activation time.
        var point = (Vector2)Input.mousePosition;
        if (panels.HitWindow(point) || !HitShopStorage(point)) return;
        owner.RequestPanel(WorkroomPanels.Kind.Storage, false);
    }

    private static string Text(string name) => LanguageText.Get("workroom.trial." + name);

    private static GameObject Space(Transform parent, string name)
    {
        var go = UiElements.New(name, parent);
        var rect = UiElements.Rect(go);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
        rect.sizeDelta = new Vector2(Width, Height);
        rect.anchoredPosition = Vector2.zero;
        return go;
    }

    private static GameObject Box(Transform parent, string name, float x, float y, float w, float h, Color color)
    {
        var image = UiElements.Image(parent, name, color, false);
        UiElements.Place(image.gameObject, x, y, w, h);
        return image.gameObject;
    }

    private void DrawRoom(Action exit, Action enterServerRoom)
    {
        var parent = roomSpace.transform;
        var art = UiElements.Image(parent, "WorkshopBackground", Color.white, false);
        art.sprite = UiSurfaceAssets.Artwork("workroom_background");
        UiElements.Place(art.gameObject, 0, 0, Width, Height);
        // The shared shop outline already exists when the room is created lazily.
        art.transform.SetAsFirstSibling();
        var door = Button(roomCanvas, parent, "Exit", Color.clear, exit);
        exitEntry = door;
        UiElements.Place(door, 65, 145, 218, 425);
        serverEntry = Button(roomCanvas, parent, "ServerRoomKey", Color.clear, enterServerRoom);
        UiElements.Place(serverEntry, ServerKeyRect.x, ServerKeyRect.y,
            ServerKeyRect.width, ServerKeyRect.height);
        DrawWallKeyArt(serverEntry.transform);
        collectionEntry = Button(roomCanvas, parent, "CollectionEntry", Color.clear, enterCollection);
        UiElements.Place(collectionEntry, CollectionKeyRect.x, CollectionKeyRect.y,
            CollectionKeyRect.width, CollectionKeyRect.height);
        var collectionArt = UiElements.Image(collectionEntry.transform, "CollectionKeyArt", Color.white, false);
        collectionArt.sprite = UiSurfaceAssets.Artwork("collection_entry_key");
        collectionArt.preserveAspect = true;
        UiElements.Stretch(collectionArt.gameObject);
        foreach (var kind in new[] { WorkroomPanels.Kind.Components, WorkroomPanels.Kind.Motherboard, WorkroomPanels.Kind.Case })
        {
            var area = WorkbenchRect(kind);
            Entry(kind, area.x, area.y, area.width, area.height);
        }
        Entry(WorkroomPanels.Kind.Storage, 1065, 542, 202, 143);
        audioSpeaker = Button(roomCanvas, parent, "AudioSpeaker", Color.clear, () =>
        {
            if (!UiElements.Alive(audioSpeaker) || !audioSpeaker.activeInHierarchy ||
                !audioSpeaker.GetComponent<Button>().interactable || panels.BlocksInput || IsDragging) return;
            var hit = UiPointer.Target();
            if (hit == null || hit.ReferenceKey() != audioSpeaker.ReferenceKey()) return;
            owner.AudioSettings.Open();
        });
        UiElements.Place(audioSpeaker, AudioSpeakerRect.x, AudioSpeakerRect.y, AudioSpeakerRect.width, AudioSpeakerRect.height);
        var speakerArt = UiElements.Image(audioSpeaker.transform, "SpeakerArt", Color.white, false);
        speakerArt.sprite = UiSurfaceAssets.Artwork("workroom_audio_speaker");
        UiElements.Stretch(speakerArt.gameObject);
        var inventoryText = WorkroomStorage.Text("room_hint") + WorkroomStorage.Text("invalid_position") +
            WorkroomStorage.Text("stored") + WorkroomStorage.Text("taken") + "0123456789";
        UiFonts.Require((inventoryText) + (inventoryText));
        inventory = new WorkroomInventoryUi(owner, roomCanvas, parent, font);
    }

    private void Entry(WorkroomPanels.Kind kind, float x, float y, float w, float h)
    {
        var button = Button(roomCanvas, roomSpace.transform, kind.ToString(), Color.clear,
            () => owner.RequestPanel(kind, true));
        UiElements.Place(button, x, y, w, h);
        roomEntries.Add(kind, button);
    }

    internal void Render(WorkroomTransition flow, Rect storeViewport)
    {
        using var performance = PerformanceTrace.Begin(PerformanceTrace.Part.View);
        var inside = flow.IsStable && flow.CurrentRegion == WorkroomTransition.Region.Workroom;
        var home = flow.IsStable && flow.CurrentRegion == WorkroomTransition.Region.Shop;
        BatchServiceDashboard.Tick(owner, home || inside);
        ProductionCycleDashboard.Tick(owner, home || inside);
        var hosted = inside ? BatchServiceWorkroomHost.HostedWindow : null;
        if (hosted != null && !owner.AudioSettings.BlocksInput && !panels.PreviewOpen && Input.GetKeyDown(KeyCode.Escape))
        {
            serviceEscapeFrame = Time.frameCount;
            WindowsHandler.CloseWindow(hosted);
        }
        FitSurfaces(home, storeViewport, Screen.width, Screen.height);
        // This exception-only button is a Unity UI action, independent of the
        // ordinary native input gate held by the unfinished physical ticket.
        var retryGrant = home && owner.StoryTransfers.NeedsGrantRetry && WorkroomNativeContext.InventoryTransferAllowed();
        retryDeskGrant.SetActive(retryGrant);
        if (retryGrant) noticeCanvas.sortingOrder = 32740;
        noticeCanvas.gameObject.SetActive(flow.IsStable && (retryGrant || hint.activeSelf && NativeGameAccess.Clock < hintUntil));
        roomCanvas.gameObject.SetActive(roomBuilt && flow.RoomVisible);
        blackCanvas.gameObject.SetActive(flow.BlocksInput && !flow.IsStable);
        black.color = new Color(0,0,0,flow.Opacity);
        if (inside || home && WorkroomNativeContext.InventoryTransferAllowed())
        {
            if (lastRoomMessageUntil != owner.Storage.MessageUntil || lastRoomMessage != owner.Storage.Message)
            {
                NotifyStorage();
            }
            var fault = owner.Storage.State.Error ?? (owner.Storage.CandidateCleanupPending ? "recovery" : null);
            if (fault != lastStorageFault)
            {
                lastStorageFault = fault;
                if (fault != null) ShowNotice(WorkroomStorage.Text(fault), 8000);
            }
        }
        else { lastRoomMessageUntil = owner.Storage.MessageUntil; lastRoomMessage = owner.Storage.Message; lastStorageFault = null; }
        using (PerformanceTrace.Begin(PerformanceTrace.Part.Panels))
            panels.Render(inside, inside || home, inside ? new Rect(0, 0, Screen.width, Screen.height) : storeViewport, owner.AudioSettings.BlocksInput || (inventory?.IsDragging ?? false) || (inventory?.SortInputHeld ?? false) || (!panels.OwnsTextInput && Input.GetKeyDown(KeyCode.Escape) && (inventory?.HasSelection ?? false)));
        using (PerformanceTrace.Begin(PerformanceTrace.Part.InventoryDrag))
            inventory?.Update(inside && (!OverServiceWindow(hosted) || inventory.IsDragging) && !owner.AudioSettings.BlocksInput && (!panels.BlocksInput || panels.StorageOpen), panels);
        shopSurface.Configure(storeViewport);
        var shopReady = shopSurface.Canvas.renderMode == RenderMode.ScreenSpaceOverlay ||
            (UiElements.Alive(shopSurface.Canvas.worldCamera) && shopSurface.Canvas.worldCamera.isActiveAndEnabled);
        shopSurface.Root.SetActive(home && shopReady && owner.ShopEntryVisible &&
            !panels.BlocksInput &&
            NativeUiHooks.Ready && Time.timeScale > 0);
        var entryReady = !owner.AudioSettings.BlocksInput && !panels.BlocksInput && !IsDragging &&
            NativeUiHooks.Ready && Time.timeScale > 0 && !Interactable.isPaused;
        if (UiElements.Alive(serverEntry))
        {
            var button = serverEntry.GetComponent<Button>();
            if (UiElements.Alive(button)) button.interactable = inside && entryReady && !panels.PreviewOpen;
            var hit = serverEntry.GetComponent<Image>();
            if (UiElements.Alive(hit)) hit.raycastTarget = inside && entryReady && !panels.PreviewOpen;
        }
        shopEntry.Update(home && shopReady && entryReady);
        entryHover.Update(roomBuilt && inside && entryReady, false);
        if (UiElements.Alive(collectionEntry))
        {
            collectionEntry.GetComponent<Button>().interactable = inside && entryReady && !panels.PreviewOpen;
            collectionEntry.GetComponent<Image>().raycastTarget = inside && entryReady && !panels.PreviewOpen;
        }
        var speakerReady = inside && entryReady && owner.AudioSettings.CanOpen;
        if (UiElements.Alive(audioSpeaker))
        {
            audioSpeaker.GetComponent<Button>().interactable = speakerReady;
            audioSpeaker.GetComponent<Image>().raycastTarget = speakerReady;
        }
        // Concrete press callbacks do not run during idle frames. Advance the
        // release tail every frame even when no handler queries mouse ownership.
        SampleStoragePointer();
        if (hint.activeSelf && NativeGameAccess.Clock >= hintUntil) hint.SetActive(false);
    }

    internal void EnsureOverlay(LetterboxCanvasBatch batch = null)
    {
        LetterboxCanvasBatch.CollectOrForget(batch, noticeCanvas, roomCanvas, blackCanvas);
        LetterboxCanvasBatch.CollectOrForget(batch, panels.Canvas);
        Overlay(noticeCanvas);
        Overlay(roomCanvas);
        Overlay(blackCanvas);
        roomCanvas.sortingOrder = RoomOrder;
        blackCanvas.sortingOrder = BlackOrder;
        // Keep our cover opaque and first in its own Canvas after UI conversion.
        // Missing coverage is a failed view and must release through normal cleanup.
        if (roomBuilt)
        {
            if (!UiElements.Alive(backdrop)) throw new InvalidOperationException("工作间覆盖底图已失效。");
            if (!backdrop.enabled) backdrop.enabled = true;
            if (!backdrop.gameObject.activeSelf) backdrop.gameObject.SetActive(true);
            if (backdrop.color != BackdropColor) backdrop.color = BackdropColor;
            if (!backdrop.raycastTarget) backdrop.raycastTarget = true;
            if (backdrop.transform.GetSiblingIndex() != 0) backdrop.transform.SetAsFirstSibling();
        }
        shopSurface.Configure(WorkroomNativeContext.StoreViewport());
        panels.EnsureOverlay(batch);
        inventory?.EnsureOverlay(batch);
    }

    internal static void Overlay(Canvas canvas)
    {
        if (!UiElements.Alive(canvas)) return;
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.worldCamera = null;
        canvas.overrideSorting = true;
    }

    private void FitSurfaces(bool home, Rect storeViewport, int width, int height)
    {
        var full = new Rect(0, 0, width, height);
        var notice = home ? storeViewport : full;
        if (fittedSurfaces is { } previous && previous.Width == width && previous.Height == height)
        {
            if (previous.Notice.Equals(notice)) return;
        }
        else Fit(roomSpace, full);
        Fit(noticeSpace, notice);
        fittedSurfaces = (notice, width, height);
    }

    internal static void Fit(GameObject space, Rect viewport)
    {
        var rect = UiElements.Rect(space);
        var scale = Mathf.Min(viewport.width / Width, viewport.height / Height);
        rect.localScale = new Vector3(scale, scale, 1);
        rect.anchoredPosition = new Vector2(viewport.center.x - Screen.width*.5f,
            viewport.center.y - Screen.height*.5f);
    }

    internal void Notify(string keyName)
    {
        ShowNotice(Text(keyName), 3000);
    }

    internal void NotifyOperation(string message) => ShowNotice(message, 2000);

    internal void NotifyStorage()
    {
        var until = owner.Storage.MessageUntil;
        var message = owner.Storage.Message;
        if (until == lastRoomMessageUntil && message == lastRoomMessage) return;
        lastRoomMessageUntil = until;
        lastRoomMessage = message;
        if (NativeGameAccess.Clock < until) ShowNotice(message, 2000);
    }

    internal void HideNotice()
    {
        // Closing a window consumes its current result, including one not yet sampled by Render.
        lastRoomMessageUntil = owner.Storage.MessageUntil;
        lastRoomMessage = owner.Storage.Message;
        hintUntil = 0;
        if (UiElements.Alive(hint)) hint.SetActive(false);
        if (UiElements.Alive(noticeCanvas)) noticeCanvas.gameObject.SetActive(false);
    }

    private void ShowNotice(string text, int duration)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        UiFonts.Require((text) + (text));
        hintText.text = text;
        hintText.richText = false;
        hintText.enableWordWrapping = true;
        hintText.enableAutoSizing = false;
        hintText.fontSize = 15;
        var height = Mathf.Clamp(hintText.GetPreferredValues(text, 868, float.PositiveInfinity).y + 20, 48, 300);
        // Explicitly above the subpanel canvas (32650), below audio and transitions.
        noticeCanvas.sortingOrder = 32660;
        UiElements.Place(hint, 190, 18, 900, height);
        UiElements.Place(hintText.gameObject, 16, 10, 868, height - 20);
        hintText.fontSizeMin = 12;
        hintText.fontSizeMax = 15;
        hintText.enableAutoSizing = true;
        hint.SetActive(true);
        hintUntil = NativeGameAccess.Clock + Math.Max(duration, Math.Min(6000, 1200 + text.Length * 45));
    }

    private static void DrawWallKeyArt(Transform parent)
    {
        var art = UiElements.Image(parent, "WallServerRoomKeyArt", Color.white, false);
        art.sprite = UiSurfaceAssets.Artwork("workroom_wall_server_key");
        UiElements.Place(art.gameObject, 0, 0, ServerKeyRect.width, ServerKeyRect.height);
    }

    public void Dispose()
    {
        var cleanup = new OwnedUiCleanup();
        // The native window is parented to the room canvas while in use.
        // Retire it before a locale rebuild or scene teardown destroys that canvas.
        BatchServiceWorkroomHost.CloseAll(owner);
        cleanup.Run("view.production-machines", () => ProductionCycleDashboard.Release(owner));
        cleanup.Run("view.batch-service", () => BatchServiceDashboard.Release(owner));
        // Stop live roots first. Each completed resource is forgotten immediately;
        // a partial failure must not send the next retry through released UI.
        cleanup.Run("view.notice.stop", () => OwnedUiCleanup.DeactivateCanvas(noticeCanvas));
        cleanup.Run("view.room.stop", () => OwnedUiCleanup.DeactivateCanvas(roomCanvas));
        cleanup.Run("view.black.stop", () => OwnedUiCleanup.DeactivateCanvas(blackCanvas));
        cleanup.Run("view.shop.stop", () => { if (UiElements.Alive(shopSurface?.Root)) shopSurface.Root.SetActive(false); });
        cleanup.Run("view.entry-hover", () => { entryHover?.Dispose(); entryHover = null; });
        cleanup.Run("view.inventory", () => { inventory?.Dispose(); inventory = null; });
        cleanup.Run("view.panels", panels.Dispose);
        cleanup.Run("view.notice.canvas", () =>
        {
            WorkroomNativeContext.ForgetLetterboxCanvases(noticeCanvas, null, null);
            UiElements.Destroy(noticeCanvas); noticeCanvas = null;
        });
        cleanup.Run("view.room.canvas", () =>
        {
            WorkroomNativeContext.ForgetLetterboxCanvases(roomCanvas, null, null);
            UiElements.Destroy(roomCanvas); roomCanvas = null;
        });
        cleanup.Run("view.black.canvas", () =>
        {
            WorkroomNativeContext.ForgetLetterboxCanvases(blackCanvas, null, null);
            UiElements.Destroy(blackCanvas); blackCanvas = null;
        });
        cleanup.Run("view.shop.surface", () =>
        {
            shopSurface?.Dispose(); shopSurface = null;
        });
        cleanup.ThrowIfFailed();
        hint = retryDeskGrant = noticeSpace = roomSpace = shopSpace = null;
        fittedSurfaces = null;
        shopEntry = null;
        shopCrate = exitEntry = serverEntry = collectionEntry = null; roomEntries.Clear(); hintText = null; backdrop = black = null; font = null;
        exitRoom = enterServerRoom = enterCollection = null; roomBuilt = false;
        storagePointerOwned = false; storagePointerFrame = -1; storageNeutralFrames = 0;
    }
}
