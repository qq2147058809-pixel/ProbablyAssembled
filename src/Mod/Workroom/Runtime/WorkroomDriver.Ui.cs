#nullable disable
using System;
using PCExpansion.Presentation.Workroom;
using UnityEngine;
using UnityEngine.EventSystems;

namespace PCExpansion;

internal sealed partial class WorkroomDriver
{
    internal enum UiPhase { Absent, Waiting, Active, Faulted, CleanupPending }
    internal UiPhase UiStatus { get; private set; }
    internal long UiGeneration { get; private set; }
    internal long UiVisit { get; private set; }
    internal bool UiFaulted => UiStatus is UiPhase.Faulted or UiPhase.CleanupPending;
    private WorkroomUiContext uiContext;
    private readonly WorkroomTransition flow;
    private WorkroomView view;
    private ServerRoomView serverView;
    private bool laptopRequested;
    private bool LaptopVisible => serverView?.LaptopVisible == true;
    private CollectionRoomView collectionView;
    private readonly StoreEntryKey storeKey;
    private readonly LetterboxCanvasBatch overlayCanvases = new();
    internal ShopEntryPositions ShopEntries { get; } = new();
    internal RoomAudioSettingsUi AudioSettings { get; }
    internal WorkroomInputLease InputLease { get; }
    private UiReference startupScene;
    private long readinessDeadline;
    private bool recoveryArmed, cleanupPending, visitOpen, languageRefreshRequested;
    private UiReference storePointer => uiContext?.Store.ReferenceKey() ?? UiReference.Zero;
    private UiReference scenePointer => uiContext?.Scene.ReferenceKey() ?? UiReference.Zero;
    private string run => uiContext?.Run;
    private int slot => uiContext?.Slot ?? 0;
    internal WorkroomUiContext UiContext => uiContext;
    internal bool OwnsUi(WorkroomUiContext context) => ReferenceEquals(uiContext, context) &&
        context.Generation == UiGeneration && !languageRefreshRequested && context.Visit == UiVisit && UiStatus == UiPhase.Active && Enabled && ContextCurrent();

    private bool ContextCurrent() => uiContext != null && SessionValid &&
        ReferenceEquals(NativeGameAccess.ExistingStore, uiContext.Store) &&
        uiContext.Store.runID == uiContext.Run && uiContext.Store.saveSlotId == uiContext.Slot &&
        Storage.State.Epoch == uiContext.Epoch &&
        OwnedUiCleanup.IsAlive(uiContext.Scene) && EmporiumEntry.Instance != null &&
        EmporiumEntry.Instance.ReferenceKey() == uiContext.Scene.ReferenceKey();

    internal Action BindUi(Action action)
    {
        var context = uiContext ?? throw new InvalidOperationException("工作间界面凭据缺失。");
        return context.Bind(action);
    }
    private void QueueUi(PlayerStore store)
    {
        if (!Enabled || UiFaulted || UiStatus is UiPhase.Waiting or UiPhase.Active ||
            !Storage.SessionMatches(store)) return;
        if (store.playerLocation != PlayerStore.PlayerLocation.IN_STORE) { visitOpen = false; return; }
        visitOpen = true;
        var scene = EmporiumEntry.Instance;
        if (!OwnedUiCleanup.IsAlive(scene)) return;
        uiContext = new WorkroomUiContext(this, store, scene, UiVisit, ++UiGeneration);
        UiStatus = UiPhase.Waiting;
        readinessDeadline = NativeGameAccess.Clock + 5000;
    }
    internal void StartupCompleted(EmporiumEntry scene)
    {
        var witness = scene.ReferenceKey();
        if (startupScene == witness) return;
        startupScene = witness;
        // Native Start may itself run for seconds. The bounded readiness window starts after it returns.
        if (UiStatus == UiPhase.Waiting && scenePointer == witness)
            readinessDeadline = NativeGameAccess.Clock + 5000;
    }
    internal void StartupFailed(Exception error) => FaultUi(error, "native-startup");
    internal void LeavingStore()
    {
        if (!visitOpen && UiStatus == UiPhase.Absent) return;
        visitOpen = false;
        if (UiFaulted) { UiGeneration++; return; }
        try { ResetUi(); }
        catch (Exception error) { NotifyUiFault(error, "leave-cleanup"); }
    }
    internal void ReturningStore()
    {
        if (visitOpen) return; // Duplicate native notifications do not replace an owned view or its deadline.
        visitOpen = true;
        UiVisit++;
        // A new store visit is an explicit recovery event. Only a completely
        // cleaned fault can retry here; retained objects/leases still require
        // the owned cleanup path in RecoverUi.
        if (UiStatus == UiPhase.Faulted && !cleanupPending) RecoverUi();
        if (UiFaulted) return;
        var store = NativeGameAccess.ExistingStore;
        if (store != null) QueueUi(store);
    }
    private void OnUiLanguageChanged()
    {
        if (UiFaulted || UiStatus == UiPhase.Absent) return;
        if (uiBuildDepth != 0) { languageRefreshRequested = true; return; }
        try
        {
            ResetScene();
            var store = NativeGameAccess.ExistingStore;
            if (store != null) QueueUi(store);
        }
        catch (Exception error) { NotifyUiFault(error, "language-cleanup"); }
    }
    // This reads readiness only. It neither creates native objects nor mutates a business owner.
    private bool ProbeUiReady()
    {
        if (!ContextCurrent() || startupScene != scenePointer) return false;
        return ReadUiReadiness();
    }
    private static bool ReadUiReadiness() =>
        WorkroomNativeContext.InventoryTransferAllowed() && WorkroomNativeContext.EventsReady(EventSystem.current) &&
        NativeUiHooks.Ready;
    private string uiFrameStage = "frame";

    private void WaitForUi()
    {
        if (UiStatus != UiPhase.Waiting) return;
        if (NativeGameAccess.Clock >= readinessDeadline)
            throw new InvalidOperationException("工作间店铺界面未在就绪期限内完成。");
        if (!ProbeUiReady()) return;
        var expected = uiContext;
        UiStatus = UiPhase.Active;
        view = new WorkroomView(this);
        BeginUiBuild();
        try
        {
            view.Build(BindUi(Exit), BindUi(RequestServerEntry), BindUi(RequestCollectionEntry));
            if (!OwnsUi(expected)) return;
            storeKey.Build();
            if (!OwnsUi(expected)) return;
        }
        finally { EndUiBuild(); }

    }
    internal void PollUiRecovery(bool focused, bool ctrl, bool shift, bool f10Held, bool f10Down)
    {
        if (!Enabled || !UiFaulted || !focused) { recoveryArmed = false; return; }
        if (!ctrl && !shift && !f10Held) { recoveryArmed = true; return; }
        if (!recoveryArmed || !ctrl || !shift || !f10Down) return;
        recoveryArmed = false;
        RecoverUi();
    }
    internal void RecoverUi()
    {
        if (!Enabled || !UiFaulted) return;
        recoveryArmed = false;
        try
        {
            ResetScene();
            var store = NativeGameAccess.ExistingStore;
            if (store != null && SessionValid && WorkroomNativeContext.InventoryTransferAllowed()) QueueUi(store);
        }
        catch (Exception error) { NotifyUiFault(error, "explicit-recovery"); }
    }
    private void TickUi()
    {
        if (UiStatus == UiPhase.Waiting) { uiFrameStage = "build"; WaitForUi(); return; }
        if (UiStatus != UiPhase.Active) return;
        PerformanceTrace.Flush();
        using var performance = PerformanceTrace.Begin(PerformanceTrace.Part.UiFrame,
            flow.RoomVisible || (view?.IsDragging ?? false));
        WorkroomNativeContext.RecoverIdleQuickTransfer();
        if (!WorkroomNativeContext.EventsReady(EventSystem.current) || !InputLease.SameEvents(EventSystem.current) ||
            view == null || !view.Alive ||
            (collectionView != null && !collectionView.Alive))
            throw new InvalidOperationException("工作间活动界面已失效。");
        ProcessEntryRequest(); ProcessStorageRequest(); ProcessRegionRequest();
        if (laptopRequested)
        {
            laptopRequested = false;
            if (CanOpenLaptop)
            {
                BeginUiBuild();
                try { EnsureServerView(); }
                finally { EndUiBuild(); }
                if (uiContext?.IsCurrent == true && !serverView.OpenDesktop(true)) view.Notify("busy");
            }
            else view.Notify("busy");
        }
        if (RegionInputHeld)
        {
            flow.Tick(Time.unscaledDeltaTime, WorkroomNativeContext.InputNeutral());
            if (flow.ReadyToSwitch) CompleteRegionSwitch();
            if (UiStatus != UiPhase.Active) return;
            if (!flow.BlocksInput) InputLease.Release();
            else InputLease.SetRegionVisible(flow.RegionVisible);
            InputLease.SetSharedInputBlocked(BlocksSharedInput);
        }
        RoomAudio.Tick();
        uiFrameStage = "audio-settings-frame";
        AudioSettings.Tick(flow.IsStable && flow.RegionVisible && Time.timeScale > 0 && !Interactable.isPaused,
            !view.IsDragging && !WorkroomNativeContext.PendingGesture() && !Storage.Busy);
        if (UiStatus != UiPhase.Active) return;
        uiFrameStage = "render";
        if (!LaptopVisible) view.Render(flow, WorkroomNativeContext.StoreViewport());
        serverView?.Render(flow.ServerRoomVisible || LaptopVisible,
            flow.IsStable && (flow.CurrentRegion == WorkroomTransition.Region.ServerRoom || LaptopVisible));
        collectionView?.Render(flow.CollectionVisible, flow.IsStable && flow.CollectionVisible);
        InputLease.SetSharedInputBlocked(BlocksSharedInput);

    }
    internal void FaultUi(Exception error, string stage)
    {
        if (UiFaulted) return;
        try { ResetUi(); }
        catch (Exception cleanup) { Core.Log?.Warning("工作间清理未完成：" + cleanup); }
        if (UiStatus != UiPhase.CleanupPending) UiStatus = UiPhase.Faulted;
        recoveryArmed = false;
        NotifyUiFault(error, stage);
    }
    private void NotifyUiFault(Exception error, string stage)
    {
        recoveryArmed = false;
        Core.Log?.Warning("工作间界面已暂停；stage=" + stage + "：" + error);
        try { StoreUIManager.Instance?.Notify(LanguageText.Get("workroom.ui.recovery"), "default"); }
        catch (Exception display) { Core.Log?.Warning("工作间恢复提示未显示：" + display.Message); }
    }
    private void ResetUi()
    {
        UiGeneration++;
        UiStatus = UiPhase.CleanupPending; cleanupPending = true; recoveryArmed = false;
        languageRefreshRequested = false;
        entryRequested = regionRequested = storageRequested = laptopRequested = false;
        if (uiBuildDepth != 0) throw new InvalidOperationException("界面正在创建；已撤销本次资格，保留原实例供显式清理。");
        requestNeutralFrames = regionNeutralFrames = storageNeutralFrames = 0;
        var cleanup = new OwnedUiCleanup();
        var settingsReleased = false; var keyReleased = false;
        cleanup.Run("ui.settings", () => { AudioSettings.Reset(); settingsReleased = true; });
        // Environment.Release owns final audio cleanup after processing has stopped.
        cleanup.Run("ui.audio", () => { if (running) RoomAudio.Reset(); });
        cleanup.Run("ui.key", () => { storeKey.Reset(); keyReleased = true; });
        cleanup.Run("ui.workroom", () => { view?.Dispose(); view = null; });
        cleanup.Run("ui.server", () => { serverView?.Dispose(); serverView = null; });
        cleanup.Run("ui.collection", () => { collectionView?.Dispose(); collectionView = null; });
        if (settingsReleased && keyReleased && view == null && serverView == null && collectionView == null)
            cleanup.Run("ui.lease", () => { InputLease.Release(); flow.Abort(); cleanupPending = false; });
        if (!cleanupPending) { uiContext = null; UiStatus = UiPhase.Absent; }
        try { cleanup.ThrowIfFailed(); }
        catch { if (!cleanupPending) UiStatus = UiPhase.Faulted; throw; }
    }
    private bool RegionAvailable(WorkroomTransition.Region target) =>
        target is WorkroomTransition.Region.ServerRoom or WorkroomTransition.Region.Collection;
    private void Warn(Exception error, string stage = "interaction") => Core.Log?.Warning("工作间交互：" + stage + "：" + error);

    private bool entryRequested;
    private long requestUntil;
    private int requestNeutralFrames;
    private bool regionRequested;
    private WorkroomTransition.Region regionTarget;
    private WorkroomTransition.Region regionSource;
    private long regionRequestUntil;
    private int regionNeutralFrames;
    private bool storageRequested, storageRequestInRoom;
    private long storageRequestUntil, storageRequestEpoch;
    private int storageNeutralFrames, storageRequestFrame;
    private bool RegionInputHeld => flow.BlocksInput || InputLease.LeaseHeld || cleanupPending;
    internal bool IsolatesStoreRegion => RegionInputHeld;
    internal bool CollectionCommandsAllowed => uiBuildDepth == 0 && ContextCurrent() && !AudioSettings.BlocksInput && UiStatus == UiPhase.Active && !regionRequested &&
        flow.IsStable && flow.CollectionVisible && WorkroomNativeContext.InventoryTransferAllowed() && NativeUiHooks.Ready &&
        Time.timeScale > 0 && !global::Interactable.isPaused && !WorkroomNativeContext.PendingGesture() &&
        !Storage.Busy && !Storage.CandidateCleanupPending;
    internal bool ServerRoomInputAllowed => uiBuildDepth == 0 && ContextCurrent() && !AudioSettings.BlocksInput && UiStatus == UiPhase.Active && !regionRequested &&
        flow.IsStable && (flow.CurrentRegion == WorkroomTransition.Region.ServerRoom || LaptopVisible) &&
        WorkroomNativeContext.InventoryTransferAllowed() && NativeUiHooks.Ready &&
        Time.timeScale > 0 && !global::Interactable.isPaused && !WorkroomNativeContext.PendingGesture(allowStableSelection: LaptopVisible);
    internal bool ServerCommandsAllowed => ServerRoomInputAllowed && !Storage.Busy && !Storage.CandidateCleanupPending;
    internal bool RoomSelectionActive => UiStatus == UiPhase.Active && (view?.HasRoomSelection ?? false);
    internal bool OwnsTextInput => UiStatus == UiPhase.Active && ((view?.OwnsTextInput ?? false) ||
        (serverView?.OwnsTextInput ?? false));
    internal bool BlocksNativeInput => StoryTransferPending || AudioSettings.BlocksInput || RegionInputHeld || (view?.BlocksPanelInput ?? false) ||
        (serverView?.BlocksPanelInput ?? false);
    internal bool BlocksSharedInput => StoryTransferPending || AudioSettings.BlocksInput || cleanupPending ||
        (RegionInputHeld && (!flow.IsStable ||
            flow.CurrentRegion is WorkroomTransition.Region.ServerRoom or WorkroomTransition.Region.Collection)) ||
        (view?.BlocksPanelInput ?? false) ||
        (serverView?.BlocksPanelInput ?? false);
    internal bool OwnsPanelMouse => LaptopVisible || AudioSettings.BlocksInput || UiStatus == UiPhase.Active &&
        (storeKey.OwnsMousePress || (view?.OwnsMousePress ?? false));
    internal bool OwnsPanelScroll => LaptopVisible || AudioSettings.BlocksInput || UiStatus == UiPhase.Active && (view?.OwnsScroll ?? false);
    internal bool OwnsPanelEscape => LaptopVisible || AudioSettings.BlocksInput || UiStatus == UiPhase.Active && (view?.OwnsEscape ?? false);
    internal bool ShopEntryVisible => view != null && UiStatus == UiPhase.Active &&
        flow.IsStable && flow.CurrentRegion == WorkroomTransition.Region.Shop &&
        StoreUIManager.Instance?.isMagnifyingMode != true && WorkroomNativeContext.InventoryTransferAllowed();
    internal bool CanRequestEntry => uiBuildDepth == 0 && ContextCurrent() && ShopEntryVisible && !entryRequested && !BlocksNativeInput &&
        !storeKey.CleanupPending &&
        !view.IsDragging && NativeUiHooks.Ready && Time.timeScale > 0 &&
        !global::Interactable.isPaused && !WorkroomNativeContext.PendingGesture();
    internal bool CanCollectCurrent(bool inRoom) => uiBuildDepth == 0 && ContextCurrent() && !AudioSettings.BlocksInput && view != null && UiStatus == UiPhase.Active && !entryRequested &&
        !regionRequested && flow.IsStable &&
        flow.CurrentRegion == (inRoom ? WorkroomTransition.Region.Workroom : WorkroomTransition.Region.Shop) &&
        !view.BlocksPanelInput && !view.IsDragging &&
        NativeUiHooks.Ready && WorkroomNativeContext.InventoryTransferAllowed() && Time.timeScale > 0 &&
        !WorkroomNativeContext.PendingGesture(allowStableSelection: true);
    internal bool HitShopStorage(Vector2 point) => ContextCurrent() && view != null &&
        flow.IsStable && flow.CurrentRegion == WorkroomTransition.Region.Shop && !BlocksNativeInput &&
        Time.timeScale > 0 && WorkroomNativeContext.InventoryTransferAllowed() && view.HitShopStorageDrop(point);
    internal bool HitShopStorageWindow(Vector2 point) => view != null && UiStatus == UiPhase.Active &&
        flow.IsStable && flow.CurrentRegion == WorkroomTransition.Region.Shop &&
        WorkroomNativeContext.InventoryTransferAllowed() && view.HitStorageWindow(point);
    internal bool CanUseBatchService(GameItem machine) => ContextCurrent() && !entryRequested && !regionRequested &&
        (BatchServiceWorkroomHost.IsHosted(machine)
            ? view != null && UiStatus == UiPhase.Active && flow.IsStable && flow.CurrentRegion == WorkroomTransition.Region.Workroom
            : ShopEntryVisible);
    internal void ShowRoomServiceWindow(PixelWindow window) => view.ShowRoomServiceWindow(window);
    internal void OpenBatchService(BatchServiceDashboard dashboard)
    {
        if (dashboard.Current && !BlocksSharedInput && !view.IsDragging)
            view.OpenBatchService(dashboard);
    }

    internal void ShowProductionPicker(ProductionCycleDashboard dashboard)
    {
        if (dashboard.Current && !BlocksSharedInput && !view.IsDragging)
            view.ShowProductionPicker(dashboard);
    }

    internal void DismissOperationNotice() => view?.HideNotice();

    internal bool TryNotifyOperation(string message)
    {
        if (cleanupPending || view == null || !flow.IsStable || !WorkroomNativeContext.InventoryTransferAllowed() || !view.Alive) return false;
        view.NotifyOperation(message);
        return true;
    }

    internal void NotifyStorage()
    {
        if (cleanupPending) return;
        // A UI notification must not interrupt native EndDrag's restoration
        // after a refusal, or change the already completed storage transaction.
        try { view?.NotifyStorage(); }
        catch (Exception ex) { Warn(ex, "storage-notice"); }
    }

    internal void RequestPanel(WorkroomPanels.Kind kind, bool inRoom)
    {
        if (uiBuildDepth != 0 || !ContextCurrent()) return;
        if (AudioSettings.BlocksInput || view == null || cleanupPending || entryRequested || regionRequested || !flow.IsStable ||
            view.BlocksPanelInput || view.IsDragging || UiState.ConsumedFrame == Time.frameCount ||
            !NativeUiHooks.Ready || Time.timeScale <= 0 || !WorkroomNativeContext.InventoryTransferAllowed()) return;
        var expected = inRoom ? WorkroomTransition.Region.Workroom : WorkroomTransition.Region.Shop;
        if (flow.CurrentRegion != expected) { view.Notify("busy"); return; }
        if (kind == WorkroomPanels.Kind.Storage)
        {
            // Unity's click can precede the native release dispatch. Keep
            // that dispatch running and open only after both have settled.
            storageRequested = true;
            storageRequestInRoom = inRoom;
            storageRequestEpoch = Storage.State.Epoch;
            storageRequestFrame = Time.frameCount;
            storageRequestUntil = NativeGameAccess.Clock + 3000;
            storageNeutralFrames = 0;
            Core.Debug("[工作间开箱] queued; room=" + inRoom + "; " + WorkroomNativeContext.GestureState());
            return;
        }
        if (WorkroomNativeContext.PendingGesture(allowStableSelection: inRoom))
        { view.Notify("busy"); return; }
        storageRequested = false;
        if (!OpenUiPanel(kind, inRoom)) return;
        InputLease.SetSharedInputBlocked(BlocksSharedInput);

    }

    internal void RequestEntry()
    {
        if (!ContextCurrent() || BlocksNativeInput || entryRequested) return;
        try
        {
            var store = WorkroomNativeContext.ExistingStore();
            if (view == null || store == null || store.ReferenceKey() != storePointer ||
                store.runID != run || store.saveSlotId != slot || !CanRequestEntry)
            { view?.Notify("unavailable"); return; }
            // Keep native input running until its click/drag release has finished.
            storageRequested = false;
            entryRequested = true;
            requestUntil = NativeGameAccess.Clock + 3000;
            requestNeutralFrames = 0;
        }
        catch (Exception ex) { entryRequested = false; Warn(ex); }
    }

    private void ProcessEntryRequest()
    {
        if (!entryRequested) return;
        if (!ShopEntryVisible || BlocksNativeInput || storeKey.CleanupPending || !NativeUiHooks.Ready ||
            Time.timeScale <= 0 || global::Interactable.isPaused)
        { entryRequested = false; view?.Notify("unavailable"); return; }
        if (NativeGameAccess.Clock >= requestUntil)
        { entryRequested = false; view.Notify("busy"); return; }
        var neutral = WorkroomNativeContext.InputNeutral() && !WorkroomNativeContext.PendingGesture();
        requestNeutralFrames = neutral ? requestNeutralFrames + 1 : 0;
        if (requestNeutralFrames < 2) return;
        entryRequested = false;
        Enter();
    }

    private bool RegionTransitionReady()
    {
        return !AudioSettings.BlocksInput && view != null && UiStatus == UiPhase.Active && !entryRequested && !storageRequested &&
            !storeKey.CleanupPending && !Storage.Busy &&
            !Storage.CandidateCleanupPending && Storage.State.PendingRecords.Count == 0 &&
            !ForeignTransfersPending &&
            !view.HasOpenPanels && !view.BlocksPanelInput && !view.OwnsTextInput &&
            !view.IsDragging && !view.HasRoomSelection &&
            !(serverView?.BlocksPanelInput ?? false) &&
            NativeUiHooks.Ready && WorkroomNativeContext.InventoryTransferAllowed() &&
            Time.timeScale > 0 && !global::Interactable.isPaused &&
            !WorkroomNativeContext.PendingGesture();
    }

    internal bool CanOpenLaptop => UiStatus == UiPhase.Active && ContextCurrent() && flow.IsStable &&
        flow.CurrentRegion is WorkroomTransition.Region.Shop or WorkroomTransition.Region.Workroom &&
        !entryRequested && !storageRequested && !regionRequested && !StoryTransferPending && !Storage.Busy &&
        !AudioSettings.BlocksInput && !LaptopVisible && serverView?.BlocksPanelInput != true && NativeUiHooks.Ready &&
        WorkroomNativeContext.InventoryTransferAllowed() && Time.timeScale > 0 && !Interactable.isPaused;

    internal void RequestLaptop()
    {
        // An incomplete cleanup retains the old view only for disposal.
        if (UiStatus != UiPhase.Active || uiBuildDepth != 0) return;
        if (CanOpenLaptop) laptopRequested = true;
        else view.Notify("busy");
    }

    private void EnsureServerView()
    {
        if (serverView == null)
        {
            serverView = new ServerRoomView(this);
            serverView.Build(RequestServerExit);
        }
        else serverView.EnsureOverlay();
    }

    internal void RequestServerEntry() => RequestRegion(WorkroomTransition.Region.ServerRoom);
    private void RequestCollectionEntry() => RequestRegion(WorkroomTransition.Region.Collection);
    private void RequestServerExit() => RequestRegion(WorkroomTransition.Region.Workroom);

    private void RequestRegion(WorkroomTransition.Region target)
    {
        var source = flow.CurrentRegion;
        if (!ContextCurrent() || regionRequested || !flow.IsStable ||
            source == target || source != WorkroomTransition.Region.Workroom && target != WorkroomTransition.Region.Workroom) return;
        try
        {
            if ((target is WorkroomTransition.Region.ServerRoom or WorkroomTransition.Region.Collection) && !RegionAvailable(target))
            { view?.NotifyOperation("内部构建：该区域尚未接入，当前工作间状态保持。"); return; }
            if (!RegionTransitionReady()) { view?.Notify("busy"); return; }
            // Unity's click can arrive before the native mouse-up tail. Start
            // the fade only after the original gesture and two neutral frames.
            regionRequested = true;
            regionTarget = target;
            regionSource = source;
            regionRequestUntil = NativeGameAccess.Clock + 3000;
            regionNeutralFrames = 0;
        }
        catch (Exception ex) { regionRequested = false; Warn(ex, "region-request"); }
    }

    private void ProcessRegionRequest()
    {
        if (!regionRequested) return;
        if (!flow.IsStable || flow.CurrentRegion != regionSource || !RegionTransitionReady())
        { regionRequested = false; return; }
        if (NativeGameAccess.Clock >= regionRequestUntil)
        { regionRequested = false; view?.Notify("busy"); return; }
        var neutral = WorkroomNativeContext.InputNeutral() && !WorkroomNativeContext.PendingGesture() &&
            !Input.GetKey(KeyCode.Escape) && !Input.GetKeyDown(KeyCode.Escape) && !Input.GetKeyUp(KeyCode.Escape);
        regionNeutralFrames = neutral ? regionNeutralFrames + 1 : 0;
        if (regionNeutralFrames < 2) return;
        regionRequested = false;
        if (regionSource == WorkroomTransition.Region.Workroom && !BatchServiceWorkroomHost.CloseAll(this))
        { view?.Notify("busy"); return; }
        view?.ReleaseItemInfo();
        serverView?.ClosePanels();
        if (!flow.Request(regionTarget)) view?.Notify("busy");
        else if (regionTarget == WorkroomTransition.Region.Shop)
            Core.Debug("[工作间] 固定出口返回店铺。");
    }

    private bool OpenUiPanel(WorkroomPanels.Kind kind, bool inRoom)
    {
        var context = uiContext;
        view.OpenPanel(kind, inRoom);
        return OwnsUi(context);
    }

    private void ProcessStorageRequest()
    {
        if (!storageRequested) return;
        var expected = storageRequestInRoom ? WorkroomTransition.Region.Workroom : WorkroomTransition.Region.Shop;
        if (view == null || cleanupPending || entryRequested || regionRequested || !flow.IsStable ||
            flow.CurrentRegion != expected ||
            Storage.State.Epoch != storageRequestEpoch || view.BlocksPanelInput || view.IsDragging ||
            !NativeUiHooks.Ready || !WorkroomNativeContext.InventoryTransferAllowed() || Time.timeScale <= 0 ||
            UiState.ConsumedFrame >= storageRequestFrame ||
            (Time.frameCount > storageRequestFrame && (Input.GetMouseButtonDown(0) ||
                Input.GetMouseButtonDown(1) || Input.GetKeyDown(KeyCode.Escape))))
        {
            storageRequested = false;
            Core.Debug("[工作间开箱] cancelled; context or new input changed.");
            return;
        }
        if (NativeGameAccess.Clock >= storageRequestUntil)
        {
            storageRequested = false;
            Core.Log?.Warning("[工作间开箱] timeout; " + WorkroomNativeContext.GestureState());
            view.Notify("busy");
            return;
        }
        var neutral = WorkroomNativeContext.InputNeutral() &&
            !WorkroomNativeContext.PendingGesture(allowStableSelection: true);
        storageNeutralFrames = neutral ? storageNeutralFrames + 1 : 0;
        if (storageNeutralFrames < 2) return;
        storageRequested = false;
        if (!OpenUiPanel(WorkroomPanels.Kind.Storage, storageRequestInRoom)) return;
        InputLease.SetSharedInputBlocked(BlocksSharedInput);
        Core.Debug("[工作间开箱] opened; room=" + storageRequestInRoom);
    }


    private void CompleteRegionSwitch()
    {
        uiFrameStage = "region-target";
        var target = flow.TargetRegion;
        BeginUiBuild();
        try
        {
            if (target == WorkroomTransition.Region.ServerRoom)
            {
                EnsureServerView();
                serverView.PrepareRoom();
            }
            else if (target == WorkroomTransition.Region.Collection)
            {
                if (collectionView == null)
                {
                    collectionView = new CollectionRoomView(this);
                    collectionView.Build(RequestServerExit);
                }
                if (!collectionView.Alive) throw new InvalidOperationException("收藏室界面创建失败。");
                collectionView.EnsureOverlay();
            }
            else if (target == WorkroomTransition.Region.Workroom)
            {
                if (view == null || !view.Alive) throw new InvalidOperationException("工作间区域不可用。");
                view.EnsureOverlay();
            }
            if (uiContext?.IsCurrent == true)
            {
                EntryTooltips.Reopen();
                flow.CommitSwitch();
            }
        }
        finally { EndUiBuild(); }
    }

    private void Enter()
    {
        if (BlocksNativeInput || view == null) return;
        var store = WorkroomNativeContext.ExistingStore();
        if (store == null || store.ReferenceKey() != storePointer || store.runID != run || store.saveSlotId != slot ||
            global::EmporiumEntry.Instance.ReferenceKey() != scenePointer ||
            !WorkroomNativeContext.InventoryTransferAllowed() || !NativeUiHooks.Ready || Time.timeScale <= 0)
        { view.Notify("unavailable"); return; }
        if (WorkroomNativeContext.PendingGesture())
        { view.Notify("busy"); return; }
        var prepared = view;
        var events = EventSystem.current;
        if (!prepared.RoomBuilt)
        {
            BeginUiBuild();
            try { prepared.EnsureRoom(); }
            finally { EndUiBuild(); }
        }
        // Native UI creation and selection callbacks can reset the session.
        if (!EntryContextMatches(prepared, events) || !CanRequestEntry) return;
        EntryTooltips.Reopen();
        InputLease.Acquire(events);
        if (!EntryContextMatches(prepared, events) || !InputLease.LeaseHeld ||
            !InputLease.SameEvents(events) || AudioSettings.BlocksInput ||
            StoryTransferPending || view.BlocksPanelInput || view.IsDragging ||
            WorkroomNativeContext.PendingGesture())
        {
            // A reset owns failed cleanup; a replacement view owns its own lease.
            if (ReferenceEquals(view, prepared) && !cleanupPending) InputLease.Release();
            return;
        }
        if (!flow.Enter()) { InputLease.Release(); return; }
        view.Render(flow, WorkroomNativeContext.StoreViewport());
        Core.Debug("[工作间试作] 店内钥匙进入；原版出门业务未调用。");

    }

    private bool EntryContextMatches(WorkroomView prepared, EventSystem events)
    {
        var current = WorkroomNativeContext.ExistingStore();
        var activeEvents = EventSystem.current;
        return ContextCurrent() && ReferenceEquals(view, prepared) && !cleanupPending && prepared.Alive &&
            current != null && current.ReferenceKey() == storePointer && current.runID == run && current.saveSlotId == slot &&
            global::EmporiumEntry.Instance.ReferenceKey() == scenePointer &&
            WorkroomNativeContext.EventsReady(events) && activeEvents != null && activeEvents.ReferenceKey() == events.ReferenceKey() &&
            flow.IsStable && flow.CurrentRegion == WorkroomTransition.Region.Shop &&
            WorkroomNativeContext.InventoryTransferAllowed() && NativeUiHooks.Ready && !storeKey.CleanupPending &&
            Time.timeScale > 0 && !global::Interactable.isPaused;
    }

    private void Exit()
    {
        RequestRegion(WorkroomTransition.Region.Shop);
    }

    internal void EnsureOverlay()
    {
        if (cleanupPending) return;
        try
        {
            view?.EnsureOverlay(overlayCanvases);
            storeKey.EnsureOverlay();
            if (flow.ServerRoomVisible || LaptopVisible) serverView?.EnsureOverlay(overlayCanvases);
            collectionView?.EnsureOverlay(overlayCanvases);
            AudioSettings.EnsureOverlay(overlayCanvases);
            overlayCanvases.Flush();
        }
        catch (Exception ex)
        {
            // Don't throw back into the game's Letterbox conversion callback.
            FaultUi(ex, "overlay");
        }
        finally { overlayCanvases.Clear(); }
    }


    internal void CollectionInputFailed(Exception error) => FaultUi(error, "collection-input");
}
