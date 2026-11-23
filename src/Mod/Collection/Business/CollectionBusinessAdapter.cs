using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.FormalR02;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

internal sealed class CollectionBusinessContext
{
    internal readonly PlayerStore Owner;
    internal readonly FormalStorage Writer;
    internal readonly string Run;
    internal readonly int Slot;
    internal readonly long Epoch;
    internal CollectionBusinessContext(PlayerStore owner, FormalStorage writer, long epoch)
    { Owner = owner; Writer = writer; Run = owner.runID; Slot = owner.saveSlotId; Epoch = epoch; }
}

// Native/cash/visitor capabilities vary. The storage writer and source state
// transformations remain real when these capabilities are exercised in isolation.
internal sealed partial class CollectionBusinessAdapter
{
    private readonly WorkroomDriver driver;
    internal CollectionBusinessAdapter(WorkroomDriver driver) { this.driver = driver; }
    internal bool Enabled => driver.Enabled;
    internal WorkroomStorageState State => driver.Storage.State;
    internal CollectionRewardRuntime Rewards => driver.CollectionRewards;
    internal StoryTransferRuntime Transfers => driver.StoryTransfers;
    internal CollectionBusinessContext? ReadContext()
    {
        var owner = NativeGameAccess.ExistingStore;
        return owner != null && driver.Enabled && State.Ready && driver.Storage.SessionMatches(owner)
            ? new CollectionBusinessContext(owner, driver.Storage.Writer, State.Epoch) : null;
    }
    internal CollectionBusinessContext? OriginalNightContext(ServerRoomRuntime.NightTicket original,
        int day, ServerRoomEconomy.DayResult result, IReadOnlyList<ServerRoomEconomy.MachineFact> facts)
    {
        if (original.FromDay != day || !ReferenceEquals(original.Plan, result) || !ReferenceEquals(original.Machines, facts) ||
            !driver.ServerRoom.OwnsNightCompletion(original)) return null;
        var source = original.Context;
        var context = new CollectionBusinessContext(source.Owner, source.Writer, source.Epoch);
        return context.Run == source.Run && context.Slot == source.Slot && IsCurrent(context) ? context : null;
    }
    internal CollectionBusinessContext? NativeContext()
    {
        var owner = NativeGameAccess.ExistingStore;
        return owner != null && driver.Enabled && driver.Storage.SessionMatches(owner)
            ? new CollectionBusinessContext(owner, driver.Storage.Writer, State.Epoch) : null;
    }
    internal bool IsCurrent(CollectionBusinessContext context) =>
        ReferenceEquals(WorkroomDriver.Current, driver) &&
        ReferenceEquals(NativeGameAccess.ExistingStore, context.Owner) && context.Owner.runID == context.Run &&
        context.Owner.saveSlotId == context.Slot && State.Epoch == context.Epoch &&
        ReferenceEquals(driver.Storage.Writer, context.Writer) && driver.Storage.SessionMatches(context.Owner);
    internal void RequireCurrent(CollectionBusinessContext context)
    { if (!IsCurrent(context)) throw new InvalidOperationException("收藏来源业务会话变化，保留原凭据。"); }
    internal bool TryRun(object lease, Action action) =>
        driver.Storage.TryRunCollectionBusiness(driver.CollectionBusiness, lease, action);
    internal FormalStoragePublication Prepare(CollectionBusinessContext context,
        IReadOnlyList<WorkroomStorageState.Record> records, CollectionLedger.Document ledger)
    {
        RequireCurrent(context);
        return driver.Storage.PrepareExternalCollectionReplacement(records, ledger, context.Epoch, State.Revision);
    }
    internal void Apply(FormalStoragePublication proof) => driver.Storage.ApplyExternalPublication(proof);
    internal CashRepairOutcome Inspect(CollectionBusinessContext context, FormalStoragePublication proof)
    {
        if (!IsCurrent(context)) return CashRepairOutcome.Unknown;
        return driver.Storage.InspectForwardPublication(proof);
    }
    internal void Refresh(CollectionBusinessContext context) { RequireCurrent(context); State.RefreshExternalPublication(); }
    internal int Cash(CollectionBusinessContext context) { RequireCurrent(context); return context.Owner.GetCash(); }
    internal void ChangeCash(CollectionBusinessContext context, int amount)
    { RequireCurrent(context); context.Owner.ModCash(amount, false); }
    internal int Day => StoreStation.GetDayCounter();
    internal bool ShopAvailable => !driver.IsolatesStoreRegion && WorkroomNativeContext.InventoryTransferAllowed() &&
        UnityEngine.Time.timeScale > 0 && !Interactable.isPaused;
    internal StoreClient? Client(CollectionBusinessContext context) => context.Owner.currentClientInstance?.GetClientBlueprint();
    internal bool ClientCurrent(CollectionBusinessContext context, StoreClient client) =>
        IsCurrent(context) && context.Owner.isClientArrived && Client(context)?.ReferenceKey() == client.ReferenceKey();
    internal bool HatMissed => driver.JiangbaiStory.Ready && driver.JiangbaiStory.Phase == "refused";
    internal bool StoryReady => driver.JiangbaiStory.Ready;
    internal bool Ordinary(StoreClient client) => !LuoxiStoryRuntime.IsStory(client) && !JiangbaiStoryRuntime.IsStory(client) &&
        !ServerOrdersRuntime.IsDelivery(client) && (Core.Clean(client.identifier) == AssemblerClients.LowerId ||
            AssemblerClients.IsPhoneAssembler(client) || UpperBuyerClients.IsBuyer(client));
    internal void LeaveGiftVisit(CollectionBusinessContext context, StoreClient client)
    {
        if (ClientCurrent(context, client)) DialogUIManager.Instance?.CurrentClientLeave(.5f);
    }
    internal void Notify(string text) { driver.Storage.NotifyText(text); }
    internal void Wake() => BusinessRuntime.Wake();
    internal void Report(string phase, Exception error)
    { Core.Log?.Warning("收藏来源 " + phase + "：" + error); }
}
