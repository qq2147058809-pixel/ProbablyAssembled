using System;
using System.Linq;
using UnityEngine.SceneManagement;

namespace PCExpansion;

internal sealed partial class WorkroomDriver
{
    private bool worldEnabled;
    private NpcCommerceRuntime? worldDoctorStockOwner;
    private bool ForeignWorldPending => StoryTransfers.Pending || NpcCommerce.Pending;
    internal bool WorldPending => ForeignWorldPending || CollectionBusiness.Pending || CollectionRewards.Pending;
    internal bool WorldDeliveryBlocked => ForeignWorldPending || CollectionBusiness.Pending;
    internal bool WorldSourceBlocked => ForeignWorldPending;
    // Only the exact consuming story ticket may cross its own world barrier.
    // Other storage callers, repairs, rewards and registered transfers remain blocked.
    internal bool StoryCustodyCommandBlocked(StoryTransferRuntime runtime, object lease) =>
        !ReferenceEquals(Current, this) || !Enabled || !ReferenceEquals(StoryTransfers, runtime) ||
        !runtime.OwnsConsumption(lease) || Placement.Pending || MachineAssembly.Pending || ComponentAssembly.Pending ||
        Recycling.Pending || PartProcessing.Pending || CashRepair.Pending || CollectionRoom.Pending ||
        CollectionRewards.Pending || CollectionBusiness.Pending || RepairPublicationPending || NpcCommerce.Pending ||
        foreignTransfers.Any(pending => pending()) ||
        storyTransfers.Any(pending => !ReferenceEquals(pending, collectionTransfer) && pending());

    internal void RetryPendingDeskGrant()
    {
        if (!StoryTransfers.NeedsGrantRetry || !WorkroomNativeContext.InventoryTransferAllowed()) return;
        try
        {
            var complete = StoryTransfers.RetryPendingGrant(out var reason);
            if (!complete) Storage.NotifyText(reason);
        }
        catch (Exception error)
        {
            Core.Log?.Warning("剧情台面交付重试未完成：" + error);
            Storage.NotifyText(LanguageText.Get("luoxi.transfer.busy"));
        }
    }
    internal void EnableWorld()
    {
        if (worldEnabled) return;
        worldDoctorStockOwner = NpcCommerce;
        worldEnabled = true;
        ModHook.OnPlaceInventorInventoryItemLate += worldDoctorStockOwner.OnDoctorStock;
        SceneManager.sceneLoaded += WorldSceneLoaded;
        SceneManager.sceneUnloaded += WorldSceneUnloaded;
        var store = NativeGameAccess.ExistingStore;
        if (store != null && Storage.SessionMatches(store)) WakeWorld(store);
    }
    internal void DisableWorld()
    {
        if (!worldEnabled) return;
        if (CollectionRewards.BeforeSessionChange() == false) throw new InvalidOperationException("收藏奖励原交接尚未完成。");
        worldEnabled = false;
        if (worldDoctorStockOwner != null) ModHook.OnPlaceInventorInventoryItemLate -= worldDoctorStockOwner.OnDoctorStock;
        worldDoctorStockOwner = null;
        SceneManager.sceneLoaded -= WorldSceneLoaded;
        SceneManager.sceneUnloaded -= WorldSceneUnloaded;
        WorldSceneChanged();
    }
    internal void WorldSessionReady(PlayerStore store)
    {
        if (!Storage.SessionMatches(store))
            throw new InvalidOperationException("收藏与NPC恢复必须等待正式Late及保管会话就绪。");
        // PlayerStore.LoadGame's native postfix precedes inventory reconnection.
        // Rebind runtime delegates here, after formal Late sidecar admission.
        NpcCommerce.RestoreAssemblers(store);
        NpcCommerce.RestoreUpperBuyer(store);
        NpcCommerce.RestoreSecurity(store);
        CollectionEffects.SessionReady(store);
        CollectionBusiness.SessionReady();
        WakeWorld(store);
    }
    internal bool BeforeWorldSave()
    {
        // Execute every recovery boundary even if an earlier one must block.
        var ready = CollectionRewards.BeforeSave();
        ready &= CollectionBusiness.BeforeSave();
        ready &= StoryTransfers.BeforeSave();
        ready &= LuoxiStory.BeforeSave();
        ready &= JiangbaiStory.BeforeSave();
        ready &= MysteriousContact.BeforeSave();
        ready &= NpcStories.BeforeSave();
        ready &= NpcCommerce.BeforeSave();
        return ready;
    }
    internal void WorldSessionLeaving()
    {
        if (CollectionRewards.BeforeSessionChange() == false) throw new InvalidOperationException("收藏奖励原交接尚未完成。");
        if (!BeforeWorldSave()) throw new InvalidOperationException("收藏或NPC交接仍未决，不能切换会话。");
        CollectionBusiness.SessionLeaving();
        CollectionEffects.SessionLeaving();
        NpcCommerce.InvalidateIntroductions();
        StoryTransfers.SessionLeaving();
        // Driver clears its story owner only after all session cleanup succeeds.
    }
    internal void WakeWorld(PlayerStore store)
    {
        if (!ReferenceEquals(Current, this) || !worldEnabled || !Storage.SessionMatches(store)) return;
        WakeNpcObservers(store);
    }
    private void WorldSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (!ReferenceEquals(Current, this) || !worldEnabled) return;
        WorldSceneChanged();
        var store = NativeGameAccess.ExistingStore;
        if (store != null) WakeWorld(store);
    }
    private void WorldSceneUnloaded(Scene scene)
    {
        if (!ReferenceEquals(Current, this) || !worldEnabled) return;
        // The driver retains native candidates/exposures across scene disposal.
        // Actual departure admission, not this late notification, settles assets.
        WorldSceneChanged();
    }
    private void WorldSceneChanged()
    {
        CollectionRewards.OnSceneChanged();
        CollectionEffects.SceneChanged();
        CollectionBusiness.SceneChanged();
    }
}
