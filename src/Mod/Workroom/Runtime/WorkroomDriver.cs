using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.FormalR02;
using PCExpansion.Presentation.Workroom;
using UnityEngine.SceneManagement;
using UnityEngine;

namespace PCExpansion;

// The environment owns this driver. It owns admitted workroom sessions and no Unity host.
internal sealed partial class WorkroomDriver
{
    private static WorkroomDriver? instance;
    private readonly Func<bool> entryEnabled;
    private readonly List<Func<bool>> foreignTransfers = new(), storyTransfers = new();
    private readonly Func<bool>? collectionTransfer;
    private readonly Func<bool> serverTransfer;
    private MachineRepairRuntime? repairRuntime, retainedRepair;
    internal readonly WorkroomStorage Storage;
    internal readonly NativeSaveRuntime SaveSession;
    internal readonly NpcCommerceRuntime NpcCommerce;
    internal readonly StoryTransferRuntime StoryTransfers;
    internal readonly NpcStoriesRuntime NpcStories;
    internal readonly LuoxiStoryRuntime LuoxiStory;
    internal readonly JiangbaiStoryRuntime JiangbaiStory;
    internal readonly MysteriousContactRuntime MysteriousContact;
    internal readonly StartingGiftsRuntime StartingGifts;
    internal readonly CashRepairRuntime CashRepair = new();
    internal readonly PartProcessingRuntime PartProcessing;
    internal readonly BatchRecyclingRuntime Recycling;
    internal readonly ComponentAssemblyRuntime ComponentAssembly;
    internal readonly MachineAssemblyRuntime MachineAssembly;
    internal readonly PlacementRuntime Placement;
    internal readonly CollectionRoomRuntime CollectionRoom;
    internal readonly CollectionRewardRuntime CollectionRewards;
    internal readonly CollectionBusinessRuntime CollectionBusiness;
    internal readonly CollectionEffectsRuntime CollectionEffects;
    internal readonly ServerOrdersRuntime ServerOrders;
    internal readonly ServerRoomRuntime ServerRoom;
    internal readonly RoomAudioRuntime RoomAudio;
    internal readonly MarketQuoteRuntime MarketQuotes;
    internal readonly ComputerManualView Manual;
    internal readonly WorkroomUiState UiState;
    private bool running, acquiredResources, scenesSubscribed, hoverFailed, lateHoverFailed;
    private int uiBuildDepth;
#if FORMAL_DIAGNOSTICS
    internal NativeAcceptanceCommands? Diagnostics;
    internal MachineRepairRuntime? OwnedRepairRuntime => repairRuntime;
#endif
    internal static WorkroomDriver? Current => instance;
    internal static bool IsEnabled => instance?.Enabled == true;
    internal static MachineRepairRuntime? RepairRuntime => instance?.repairRuntime;
    private static WorkroomDriver Required => instance ?? throw new InvalidOperationException("工作间Driver尚未配置。");
    internal WorkroomDriver(Func<bool> isEnabled, Func<bool> transactionsReady)
    {
        if (instance != null) throw new InvalidOperationException("已有工作间Driver拥有当前接入。");
        entryEnabled = isEnabled;
        Storage = new WorkroomStorage(this);
        SaveSession = new NativeSaveRuntime(this, transactionsReady);
        NpcCommerce = new NpcCommerceRuntime(this);
        StoryTransfers = new StoryTransferRuntime(this);
        NpcStories = new NpcStoriesRuntime(this);
        LuoxiStory = new LuoxiStoryRuntime(this);
        JiangbaiStory = new JiangbaiStoryRuntime(this);
        MysteriousContact = new MysteriousContactRuntime(this);
        StartingGifts = new StartingGiftsRuntime(this);
        PartProcessing = new PartProcessingRuntime(new PartProcessingAdapter(this));
        Recycling = new BatchRecyclingRuntime(new BatchRecyclingAdapter(this));
        ComponentAssembly = new ComponentAssemblyRuntime(new ComponentAssemblyAdapter(this));
        MachineAssembly = new MachineAssemblyRuntime(new MachineAssemblyAdapter(this));
        Placement = new PlacementRuntime(new PlacementAdapter(this));
        ServerRoom = new ServerRoomRuntime(this);
        CollectionEffects = new CollectionEffectsRuntime(this);
        ServerOrders = new ServerOrdersRuntime(this);
        CollectionRoom = new CollectionRoomRuntime(new CollectionRoomAdapter(this));
        CollectionRewards = new CollectionRewardRuntime(new CollectionRewardAdapter(this));
        CollectionBusiness = new CollectionBusinessRuntime(new CollectionBusinessAdapter(this));
        UiState = new WorkroomUiState(this);
        flow = new WorkroomTransition(OnRegionArrival);
        InputLease = new WorkroomInputLease(this);
        RoomAudio = new RoomAudioRuntime(this, new ServerRoomAudioFacts(this));
        MarketQuotes = new MarketQuoteRuntime(this);
        Manual = new ComputerManualView(this);
        AudioSettings = new RoomAudioSettingsUi(this);
        storeKey = new StoreEntryKey(this);
        serverTransfer = () => ServerRoom.AssetPending || ServerOrders.Pending;
        RegisterForeignTransfer(serverTransfer);
        collectionTransfer = () => WorldPending;
        RegisterForeignTransfer(collectionTransfer, true);
        instance = this;
    }
    internal void Enable()
    {
        if (running) return;
        StartNpcObservers();
        acquiredResources = true;
        scenesSubscribed = true;
        SceneManager.sceneLoaded += SceneLoaded;
        SceneManager.sceneUnloaded += SceneUnloaded;
        ModHook.OnLeavingStoreEarly += LeavingStore;
        ModHook.OnReturningStoreLate += ReturningStore;
        LanguageText.LanguageChanged += OnUiLanguageChanged;
        ServerRoom.Attach();
        CollectionEffects.Attach();
        ServerOrders.Attach();
        EnableWorld();
        running = true;
    }
    internal void StopProcessing() => running = false;
    internal void Release()
    {
#if FORMAL_DIAGNOSTICS
        Diagnostics?.PrepareRelease();
#endif
        if (!RecoverProcessing() || !CollectionRewards.BeforeSessionChange()) throw new InvalidOperationException("处理或奖励原凭据未决，保留Driver所有者。");
        if (!ServerOrders.BeforeSessionChange()) throw new InvalidOperationException("预订送货原凭据未决，保留Driver所有者。");
        if (!ServerRoom.BeforeSessionChange()) throw new InvalidOperationException("机房资产或日结未决，保留Driver所有者。");
        StartingGifts.PrepareRelease();
        NpcCommerce.PrepareRelease();
        StoryTransfers.PrepareRelease();
        NpcStories.PrepareRelease();
        LuoxiStory.PrepareRelease();
        JiangbaiStory.PrepareRelease();
        MysteriousContact.PrepareRelease();
        Storage.PrepareRelease();
        CollectionBusiness.PrepareRelease();
        ServerRoom.PrepareRelease();
        ServerOrders.PrepareRelease();
        StopProcessing();
        var cleanup = new OwnedUiCleanup();
        cleanup.Run("driver.npc-observers", StopNpcObservers);
        // The inventory reader can open before workroom resources are enabled.
        cleanup.Run("driver.manual", Manual.Release);
        if (!acquiredResources)
        {
            cleanup.Run("driver.ui-state", UiState.Release);
            cleanup.ThrowIfFailed();
            OperationNotices.Release();
            UiSurfaceAssets.Release();
            return;
        }
        cleanup.Run("driver.collection-business", CollectionBusiness.Release);
        cleanup.Run("driver.collection-effects", CollectionEffects.Release);
        cleanup.Run("driver.market-quotes", MarketQuotes.Release);
        cleanup.Run("driver.events", () =>
        {
            if (!scenesSubscribed) return;
            SceneManager.sceneLoaded -= SceneLoaded; SceneManager.sceneUnloaded -= SceneUnloaded;
            ModHook.OnLeavingStoreEarly -= LeavingStore;
            ModHook.OnReturningStoreLate -= ReturningStore;
            LanguageText.LanguageChanged -= OnUiLanguageChanged;
            scenesSubscribed = false;
        });
        cleanup.Run("driver.world", DisableWorld);
        cleanup.Run("driver.server-orders", ServerOrders.Release);
        cleanup.Run("driver.server-runtime", ServerRoom.Release);
#if FORMAL_DIAGNOSTICS
        cleanup.Run("driver.diagnostics", () => Diagnostics?.Workroom.CancelQueued());
#endif
        cleanup.Run("driver.ui", ResetScene);
        cleanup.Run("driver.repair", RetireRepairRuntime);
        cleanup.Run("driver.business", BusinessRuntime.ChangingSession);
        cleanup.Run("driver.notices", OperationNotices.Release);
        // The authoritative session remains reachable if any UI/input or asset cleanup is incomplete.
        cleanup.ThrowIfFailed();
        cleanup.Run("driver.ui-state", UiState.Release);
        // Shared generated art is still used by retained views when UI cleanup fails.
        cleanup.Run("driver.surfaces", UiSurfaceAssets.Release);
        cleanup.Run("driver.browser-art", ServerRoomBrowserArt.Release);
        cleanup.Run("driver.rack-art", ServerRoomStatusArt.Release);
        cleanup.ThrowIfFailed();
        if (!RecoverRepairPublication()) throw new InvalidOperationException("维修提交仍未明确，保留旧凭据。");
        StartingGifts.Release();
        NpcCommerce.Release();
        NpcStories.Release();
        LuoxiStory.Release();
        JiangbaiStory.Release();
        MysteriousContact.Release();
        Storage.Release();
        acquiredResources = false;
    }
    internal void Detach()
    {
        Release();
        if (ReferenceEquals(instance, this)) instance = null;
    }
    internal void ResetScene()
    {
        PartProcessing.ResetPreviews();
        Recycling.ResetPreviews();
        ComponentAssembly.ResetPreviews();
        MachineAssembly.ResetPreviews();
        Placement.ResetPreviews();
        CollectionRoom.ResetPreviews();
        CollectionRewards.OnSceneChanged();
        try { ResetUi(); }
        finally { UiFonts.Reset(); }
        hoverFailed = lateHoverFailed = false;
    }
    internal void Tick()
    {
        PollRecoveryInput();
        if (!SessionValid) return;
        TickUi();
        if (UiStatus != UiPhase.Active || hoverFailed) return;
        try { UiElements.UpdateHover(); }
        catch (Exception error) { hoverFailed = true; FaultUi(error, "hover"); }
    }
    // This is outside the native InputActionManager and before session admission's early return.
    private void PollRecoveryInput()
    {
        if (!UiFaulted) return;
        PollUiRecovery(Application.isFocused,
            Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl),
            Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift),
            Input.GetKey(KeyCode.F10), Input.GetKeyDown(KeyCode.F10));
    }
    internal void LateTick()
    {
        if (!SessionValid || UiStatus != UiPhase.Active) return;
        try { storeKey.Update(); }
        catch (Exception error) { FaultUi(error, "key-frame"); }
        if (UiStatus != UiPhase.Active || lateHoverFailed) return;
        try { EntryOutlineView.LateUpdate(); }
        catch (Exception error) { lateHoverFailed = true; FaultUi(error, "entry-hover"); }
    }
    internal void SessionReady(PlayerStore store)
    {
#if FORMAL_DIAGNOSTICS
        Diagnostics?.Workroom.CancelQueued();
#endif
        var owner = this;
        if (!RecoverProcessing() || !RecoverRepairPublication()) throw new InvalidOperationException("旧处理事务提交结果尚未确认，不能绑定新会话。");
        owner.ResetScene();
        owner.RetireRepairRuntime();
        owner.Storage.SessionReady(store);
        owner.NpcCommerce.SessionReady(store);
        owner.NpcStories.SessionReady(store);
        owner.LuoxiStory.SessionReady(store);
        owner.JiangbaiStory.SessionReady(store);
        owner.MysteriousContact.SessionReady(store);
#if FORMAL_R04
        owner.WorldSessionReady(store);
        owner.BindServerRoomSession(store);
#endif
        owner.StartRepairRuntime();
        owner.UiVisit++; owner.QueueUi(store);
        BusinessRuntime.Wake();
    }
    internal void SessionLeaving()
    {
        var owner = this;
        if (!RecoverProcessing() || !RecoverRepairPublication()) throw new InvalidOperationException("处理事务提交结果尚未确认，不能切换会话。");
        if (owner.uiBuildDepth != 0) throw new InvalidOperationException("工作间界面仍在创建，不能切换会话。");
        owner.StartingGifts.PrepareRelease();
        owner.StoryTransfers.PrepareRelease();
        owner.NpcStories.PrepareRelease();
        owner.LuoxiStory.PrepareRelease();
        owner.JiangbaiStory.PrepareRelease();
        owner.MysteriousContact.PrepareRelease();
        owner.Manual.SessionLeaving();
#if FORMAL_DIAGNOSTICS
        Diagnostics?.Workroom.CancelQueued();
#endif
#if FORMAL_R04
        owner.WorldSessionLeaving();
        owner.LeaveServerRoomSession();
#endif
        owner.ResetScene();
        owner.RetireRepairRuntime();
        owner.StartingGifts.SessionLeaving();
        owner.NpcCommerce.SessionLeaving();
        owner.NpcStories.SessionLeaving();
        owner.LuoxiStory.SessionLeaving();
        owner.JiangbaiStory.SessionLeaving();
        owner.MysteriousContact.SessionLeaving();
        owner.UiState.SessionLeaving();
        owner.Storage.SessionLeaving();
        BusinessRuntime.ChangingSession();
    }
    private void SceneLoaded(Scene scene, LoadSceneMode mode)
    {
#if FORMAL_DIAGNOSTICS
        Diagnostics?.Workroom.CancelQueued();
#endif
        Placement.ResetPreviews();
        CollectionRoom.ResetPreviews();
        RetireRepairRuntime(); StartRepairRuntime(); BusinessRuntime.Wake();
    }
    private void SceneUnloaded(Scene scene)
    {
#if FORMAL_DIAGNOSTICS
        Diagnostics?.Workroom.CancelQueued();
#endif
        if (uiContext != null && uiContext.SceneHandle == scene.handle)
            try { UiVisit++; ResetScene(); }
            catch (Exception error) { NotifyUiFault(error, "scene-cleanup"); }
        RetireRepairRuntime(); StartRepairRuntime();
    }

    // A preview belongs to one admitted session and scene. Replacing this owner
    // invalidates old button tokens even when the same save slot is loaded again.
    private void StartRepairRuntime()
    {
        if (SessionValid && RecoverRepairPublication())
            repairRuntime = new MachineRepairRuntime(new MachineRepairAdapter(), RetainRepairRuntime);
    }
    private void RetainRepairRuntime(MachineRepairRuntime runtime) => retainedRepair = runtime;
    private void RetireRepairRuntime()
    {
        var runtime = repairRuntime;
        repairRuntime = null;
        if (runtime == null) return;
        runtime.Retire();
        if (runtime.HasUnresolvedPublication) RetainRepairRuntime(runtime);
    }

    // The runtime remains attached to this driver across UI and scene replacement.
    // Explicit lifecycle/save/processing requests recover before querying Busy.
    internal static bool RecoverCashRepair() => instance?.CashRepair.RecoverPending() ?? true;

    // Clear original NPC candidates before collection recovery asks for its storage lease.
    internal static bool RecoverProcessing() => (instance?.NpcCommerce.BeforeSave() ?? true) && (instance?.Storage.RecoverPending() ?? true) && (instance?.Placement.RecoverPending() ?? true) && RecoverCashRepair() &&
        (instance?.PartProcessing.RecoverPending() ?? true) && (instance?.Recycling.RecoverPending() ?? true) && (instance?.ComponentAssembly.RecoverPending() ?? true) && (instance?.MachineAssembly.RecoverPending() ?? true) && (instance?.CollectionRoom.RecoverPending() ?? true) && (instance?.CollectionRewards.RecoverPending() ?? true) && (instance?.CollectionBusiness.BeforeSave() ?? true);
    internal static bool CollectionBusinessPending => instance?.CollectionBusiness.Pending == true;
    internal static bool CollectionRewardPending => instance?.CollectionRewards.Pending == true;
    internal static bool CollectionRoomPending => instance?.CollectionRoom.Pending == true;
    internal static bool PlacementPending => instance?.Placement.Pending == true;
    internal static bool PartProcessingPending => instance?.PartProcessing.Pending == true;
    internal static bool RecyclingPending => instance?.Recycling.Pending == true;
    internal static bool ComponentAssemblyPending => instance?.ComponentAssembly.Pending == true;
    internal static bool MachineAssemblyPending => instance?.MachineAssembly.Pending == true;

    internal static bool PartCommandBlocked(PartProcessingRuntime runtime, object lease)
    {
        var owner = instance;
        return owner == null || !owner.Enabled || !ReferenceEquals(owner.PartProcessing, runtime) ||
            !runtime.OwnsOperation(lease) || owner.Placement.Pending || owner.MachineAssembly.Pending || owner.ComponentAssembly.Pending || owner.Recycling.Pending || owner.CashRepair.Pending || owner.CollectionRoom.Pending || owner.CollectionRewards.Pending || owner.CollectionBusiness.Pending || RepairPublicationPending ||
            owner.foreignTransfers.Any(pending => pending()) || owner.storyTransfers.Any(pending => pending());
    }

    internal static bool RecyclingCommandBlocked(BatchRecyclingRuntime runtime, object lease)
    {
        var owner = instance;
        return owner == null || !owner.Enabled || !ReferenceEquals(owner.Recycling, runtime) ||
            !runtime.OwnsOperation(lease) || owner.Placement.Pending || owner.MachineAssembly.Pending || owner.ComponentAssembly.Pending || owner.PartProcessing.Pending || owner.CashRepair.Pending || owner.CollectionRoom.Pending || owner.CollectionRewards.Pending || owner.CollectionBusiness.Pending || RepairPublicationPending ||
            owner.foreignTransfers.Any(pending => pending()) || owner.storyTransfers.Any(pending => pending());
    }

    internal static bool AssemblyCommandBlocked(ComponentAssemblyRuntime runtime, object lease)
    {
        var owner = instance;
        return owner == null || !owner.Enabled || !ReferenceEquals(owner.ComponentAssembly, runtime) ||
            !runtime.OwnsOperation(lease) || owner.Placement.Pending || owner.MachineAssembly.Pending || owner.Recycling.Pending || owner.PartProcessing.Pending || owner.CashRepair.Pending ||
            owner.CollectionRoom.Pending || owner.CollectionRewards.Pending || owner.CollectionBusiness.Pending || RepairPublicationPending || owner.foreignTransfers.Any(pending => pending()) || owner.storyTransfers.Any(pending => pending());
    }

    internal static bool MachineCommandBlocked(MachineAssemblyRuntime runtime, object lease)
    {
        var owner = instance;
        return owner == null || !owner.Enabled || !ReferenceEquals(owner.MachineAssembly, runtime) ||
            !runtime.OwnsOperation(lease) || owner.Placement.Pending || owner.ComponentAssembly.Pending || owner.Recycling.Pending || owner.PartProcessing.Pending ||
            owner.CashRepair.Pending || owner.CollectionRoom.Pending || owner.CollectionRewards.Pending || owner.CollectionBusiness.Pending || RepairPublicationPending ||
            owner.foreignTransfers.Any(pending => pending()) || owner.storyTransfers.Any(pending => pending());
    }

    internal static bool PlacementCommandBlocked(PlacementRuntime runtime, object lease)
    {
        var owner = instance;
        return owner == null || !owner.Enabled || !ReferenceEquals(owner.Placement, runtime) ||
            !runtime.OwnsOperation(lease) || owner.MachineAssembly.Pending || owner.ComponentAssembly.Pending ||
            owner.Recycling.Pending || owner.PartProcessing.Pending || owner.CashRepair.Pending || owner.CollectionRoom.Pending || owner.CollectionRewards.Pending || owner.CollectionBusiness.Pending || RepairPublicationPending ||
            owner.foreignTransfers.Any(pending => pending()) || owner.storyTransfers.Any(pending => pending());
    }

    internal static bool CollectionRoomCommandBlocked(CollectionRoomRuntime runtime, object lease)
    {
        var owner = instance;
        return owner == null || !owner.Enabled || !ReferenceEquals(owner.CollectionRoom, runtime) ||
            !runtime.OwnsOperation(lease) || owner.Placement.Pending || owner.MachineAssembly.Pending ||
            owner.ComponentAssembly.Pending || owner.Recycling.Pending || owner.PartProcessing.Pending ||
            owner.CashRepair.Pending || owner.CollectionRewards.Pending || owner.CollectionBusiness.Pending || RepairPublicationPending || owner.foreignTransfers.Any(pending => pending()) ||
            owner.storyTransfers.Any(pending => pending());
    }

    internal static bool RepairPublicationPending => instance?.repairRuntime?.HasUnresolvedPublication == true ||
        instance?.retainedRepair?.HasUnresolvedPublication == true;

    // Inspect the original attempt before checking Busy. No transaction is replayed
    // and a retired command stays reachable even if a native callback retired its UI.
    internal static bool RecoverRepairPublication()
    {
        var owner = instance;
        if (owner == null) return true;
        owner.repairRuntime?.RecoverPending();
        if (!ReferenceEquals(owner.retainedRepair, owner.repairRuntime))
            owner.retainedRepair?.RecoverPending();
        if (owner.retainedRepair?.HasUnresolvedPublication == false) owner.retainedRepair = null;
        return !RepairPublicationPending;
    }

    internal static void OpenRepairPreview(string family)
    {
        instance?.OpenOwnedRepairPreview(family);
    }

    internal MachineRepairRuntime? OpenOwnedRepairPreview(string family)
    {
        if (!ReferenceEquals(instance, this) || !SessionValid || !RecoverRepairPublication()) return null;
        if (repairRuntime == null) StartRepairRuntime();
        repairRuntime?.OpenPreview(family);
        return repairRuntime;
    }

    public bool Enabled => running && entryEnabled();
    public bool SessionValid => Enabled && Storage.Ready;
    public bool SaveHooksReady => SaveSession.Enabled;
    public bool ForeignTransfersPending => Placement.Pending || MachineAssembly.Pending || ComponentAssembly.Pending || Recycling.Pending || PartProcessing.Pending || CashRepair.Pending || CollectionRoom.Pending || CollectionRewards.Pending || CollectionBusiness.Pending || RepairPublicationPending || foreignTransfers.Any(pending => pending());
    public bool StoryTransferPending => storyTransfers.Any(pending => pending());
#if FORMAL_R04
    // A server operation bypasses only its own active asset lease. Night progress
    // is deliberately not a foreign-transfer barrier for ordinary workroom actions.
    internal static bool ServerRoomCommandBlocked(ServerRoomRuntime server, object lease)
    {
        var owner = instance;
        return owner == null || !owner.Enabled || !ReferenceEquals(owner.ServerRoom, server) ||
            !server.OwnsOperation(lease) || owner.ServerOrders.Pending || owner.Placement.Pending ||
            owner.MachineAssembly.Pending || owner.ComponentAssembly.Pending || owner.Recycling.Pending ||
            owner.PartProcessing.Pending || owner.CashRepair.Pending || owner.CollectionRoom.Pending ||
            owner.CollectionRewards.Pending || owner.CollectionBusiness.Pending || RepairPublicationPending ||
            owner.foreignTransfers.Any(pending => !ReferenceEquals(pending, owner.serverTransfer) && pending()) ||
            owner.storyTransfers.Any(pending => pending());
    }

    internal static bool CollectionRewardCommandBlocked(CollectionRewardRuntime reward, object lease)
    {
        var runtime = instance;
        return runtime == null || !runtime.Enabled || !ReferenceEquals(runtime.CollectionRewards, reward) || !reward.OwnsOperation(lease) ||
            runtime.Placement.Pending || runtime.MachineAssembly.Pending || runtime.ComponentAssembly.Pending || runtime.Recycling.Pending ||
            runtime.PartProcessing.Pending || runtime.CashRepair.Pending || runtime.CollectionRoom.Pending || RepairPublicationPending ||
            runtime.foreignTransfers.Any(pending => pending()) ||
            runtime.storyTransfers.Any(pending => !ReferenceEquals(pending, runtime.collectionTransfer) && pending()) ||
            runtime.WorldDeliveryBlocked;
    }
    internal static bool CollectionBusinessCommandBlocked(CollectionBusinessRuntime business, object lease)
    {
        var runtime = instance;
        return runtime == null || !runtime.Enabled || !ReferenceEquals(runtime.CollectionBusiness, business) ||
            !business.OwnsOperation(lease) || runtime.Placement.Pending || runtime.MachineAssembly.Pending ||
            runtime.ComponentAssembly.Pending || runtime.Recycling.Pending || runtime.PartProcessing.Pending ||
            runtime.CashRepair.Pending || runtime.CollectionRoom.Pending || runtime.CollectionRewards.Pending ||
            RepairPublicationPending || runtime.foreignTransfers.Any(pending => pending()) ||
            runtime.storyTransfers.Any(pending => !ReferenceEquals(pending, runtime.collectionTransfer) && pending()) ||
            runtime.WorldSourceBlocked;
    }
#endif
    public bool CollectionShopOpen => CollectionBusiness.ShopOpen;
    internal void RegisterForeignTransfer(Func<bool> pending, bool story = false) =>
        (story ? storyTransfers : foreignTransfers).Add(pending ?? throw new ArgumentNullException(nameof(pending)));
    internal bool BeforeSessionChange(PlayerStore owner, string method) => RecoverProcessing() && RecoverRepairPublication() && uiBuildDepth == 0 &&
#if FORMAL_R04
        (CanLeaveServerRoomSession() & BeforeWorldSave()) &&
#endif
        !ForeignTransfersPending && !StoryTransferPending && Storage.BeforeSessionChange();
    public void CloseCollectionShop()
    {
        if (!CollectionShopOpen) return;
        CollectionBusiness.CloseShop();
    }
    public void BeginUiBuild() => uiBuildDepth++;
    public void EndUiBuild()
    {
        if (uiBuildDepth == 0) throw new InvalidOperationException("界面创建范围不匹配。");
        uiBuildDepth--;
        if (uiBuildDepth == 0 && languageRefreshRequested)
        {
            languageRefreshRequested = false;
            OnUiLanguageChanged();
        }
    }
    public void OnRegionArrival(WorkroomTransition.Region previous, WorkroomTransition.Region current)
    {
        RoomAudio.EnterRegion(current);
#if FORMAL_R04
        CollectionEffects.OnArrival(previous, current);
#endif
#if FORMAL_DIAGNOSTICS
        Diagnostics?.Workroom.OnRegionArrival(previous, current);
#endif
    }

}

internal static class BusinessRuntime
{
    internal static void Wake() => BusinessWork.Schedule("world-bind", Dispatch);
    private static bool Dispatch()
    {
        var store = NativeGameAccess.ExistingStore;
        var storage = WorkroomDriver.Current?.Storage;
        if (store == null || storage?.SessionMatches(store) != true) return false;
        storage.WorldChanged(store);
#if FORMAL_R04
        WorkroomDriver.Current?.WakeServerRoom(store);
        WorkroomDriver.Current?.WakeWorld(store);
#endif
        return false;
    }
    internal static void ChangingSession() => BusinessWork.CancelAll();
}
