using System;
using System.Linq;
using UnityEngine.SceneManagement;

namespace PCExpansion;

internal sealed partial class WorkroomDriver
{
    private bool worldEnabled;
    private NpcCommerceRuntime? worldDoctorStockOwner;
    private bool ForeignWorldPending => StoryTransfers.InProgress || NpcCommerce.InProgress;
    internal bool WorldPending => ForeignWorldPending || CollectionBusiness.Pending || CollectionRewards.Pending;
    internal bool WorldDeliveryBlocked => ForeignWorldPending || CollectionBusiness.Pending;
    internal bool WorldSourceBlocked => ForeignWorldPending;
    // Only the exact consuming story ticket may cross its own world barrier.
    // Other storage callers, repairs, rewards and registered transfers remain blocked.
    internal bool StoryCustodyCommandBlocked(StoryTransferRuntime runtime, object lease) =>
        !ReferenceEquals(Current, this) || !Enabled || !ReferenceEquals(StoryTransfers, runtime) ||
        !runtime.OwnsConsumption(lease) || Placement.Pending || MachineAssembly.Pending || ComponentAssembly.Pending ||
        Recycling.Pending || PartProcessing.Pending || CollectionRoom.Pending ||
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
        CollectionRewards.SessionReady();
        CollectionEffects.SessionReady(store);
        CollectionBusiness.SessionReady();
        WakeWorld(store);
    }
    internal bool BeforeWorldSave()
    {
        // Persist an observed merchant departure before the writer encodes the save.
        CollectionBusiness.PersistMerchantDepartureBeforeSave();
        return true;
    }
    internal void WorldSessionLeaving()
    {
        var cleanup = new OwnedUiCleanup();
        cleanup.Run("world.rewards", CollectionRewards.SessionLeaving);
        cleanup.Run("world.business", CollectionBusiness.SessionLeaving);
        cleanup.Run("world.effects", CollectionEffects.SessionLeaving);
        cleanup.Run("world.introductions", NpcCommerce.InvalidateIntroductions);
        cleanup.Run("world.story-transfers", StoryTransfers.SessionLeaving);
        cleanup.ThrowIfFailed();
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
