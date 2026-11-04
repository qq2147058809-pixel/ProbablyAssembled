using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.FormalR02;
using PCExpansion.Logic.Workroom;

namespace PCExpansion;

internal sealed class ServerRoomContext
{
    internal readonly PlayerStore Owner;
    internal readonly FormalStorage Writer;
    internal readonly string Run;
    internal readonly int Slot;
    internal readonly long Epoch;
    internal ServerRoomContext(PlayerStore owner, FormalStorage writer, long epoch)
    { Owner = owner; Writer = writer; Run = owner.runID; Slot = owner.saveSlotId; Epoch = epoch; }
}

internal sealed class ServerRoomAdapter
{
    private readonly WorkroomDriver driver;
    internal ServerRoomAdapter(WorkroomDriver driver) { this.driver = driver; }
    internal WorkroomStorageState Storage => driver.Storage.State;
    internal ServerRoomContext ReadContext(PlayerStore owner)
    {
        if (!driver.Enabled || !ReferenceEquals(NativeGameAccess.ExistingStore, owner) ||
            !driver.Storage.SessionMatches(owner) || !Storage.Ready)
            throw new InvalidOperationException("机房必须等待正式保管会话就绪。");
        return new ServerRoomContext(owner, driver.Storage.Writer, Storage.Epoch);
    }
    internal bool IsCurrent(ServerRoomContext context) =>
        ReferenceEquals(WorkroomDriver.Current, driver) && driver.Enabled &&
        ReferenceEquals(NativeGameAccess.ExistingStore, context.Owner) && context.Owner.runID == context.Run &&
        context.Owner.saveSlotId == context.Slot && Storage.Epoch == context.Epoch &&
        ReferenceEquals(driver.Storage.Writer, context.Writer) && driver.Storage.SessionMatches(context.Owner);
    internal void RequireCurrent(ServerRoomContext context)
    { if (!IsCurrent(context)) throw new InvalidOperationException("机房原会话已变化，保留原操作凭据。"); }
    internal bool TryRun(object lease, Action action) => driver.Storage.TryRunServerRoom(driver.ServerRoom, lease, action);
    internal bool CommandsAllowed => driver.ServerRoomInputAllowed;
    internal int Day => StoreStation.GetDayCounter();
    internal bool DayAvailable => StoreStation.Instance?.storeEventManager != null;
    internal int Cash(ServerRoomContext context) => context.Owner.GetCash();
    internal void ChangeCash(ServerRoomContext context, int delta)
    {
        if (delta < 0) context.Owner.PayMoney(checked(-delta), false);
        else if (delta > 0) context.Owner.ModCash(delta, false);
    }
    internal (bool Present, string? Raw) Read(ServerRoomContext context) =>
        context.Owner.modData != null && context.Owner.modData.TryGetValue(ServerRoomStateCodec.SaveKey, out var raw)
            ? (true, raw) : (false, null);
    internal void Write(ServerRoomContext context, string raw)
    {
        context.Owner.modData ??= new Dictionary<string, string>();
        context.Owner.modData[ServerRoomStateCodec.SaveKey] = raw;
    }
    internal CollectionBenefits.Snapshot Benefits
    {
        get
        {
            var current = driver.CollectionEffects.Current;
            return current.Ready ? current.Benefits : throw new InvalidOperationException("收藏展示状态不可用。");
        }
    }
    internal long BenefitsRevision => driver.CollectionEffects.Current.BenefitsRevision;
    internal long PresentationRevision => driver.CollectionEffects.Current.PresentationRevision;
    internal string LeaseSource(CollectionBenefits.Snapshot benefits) =>
        CollectionServerFacts.LeaseSource(Storage.Collection, benefits);
    internal IReadOnlyList<ServerRoomEconomy.MachineFact> Machines(ServerRoomState.Document module) =>
        ServerRoomMachineFacts.Read(driver.Storage.State, module);
    internal ServerRoomEconomy.MachineFact Machine(ServerRoomState.Document module, string id) =>
        ServerRoomMachineFacts.Read(driver.Storage.State, module, id);
    internal (bool Active, string Identity) MarketEvent()
    {
        var manager = StoreStation.Instance?.storeEventManager ??
            throw new InvalidOperationException("原版事件管理器尚未就绪。");
        if (!manager.IsEventActive(MarketEventCatalog.CryptoId)) return (false, "");
        foreach (var current in manager.GetActiveEvents())
            if (current != null && Core.Clean(current.identifier) == MarketEventCatalog.CryptoId)
                return (true, MarketEventCatalog.CryptoId + ":" + current.startDay);
        throw new InvalidOperationException("暴涨事件缺少可验证的事件记录。");
    }
    internal FormalStoragePublication PrepareStorage(ServerRoomContext context, ServerRoomState.Document module,
        IReadOnlyList<WorkroomStorageState.Record> records)
    {
        var ledger = CollectionStateCodec.Rebind(Storage.Collection, records);
        ValidateRacks(module, records, ledger);
        return driver.Storage.PrepareExternalCollectionReplacement(records, ledger, context.Epoch, Storage.Revision);
    }
    internal void ValidateRacks(ServerRoomState.Document module) => ValidateRacks(module, Storage.Items, Storage.Collection);
    private static void ValidateRacks(ServerRoomState.Document module, IReadOnlyList<WorkroomStorageState.Record> records,
        CollectionLedger.Document ledger)
    {
        CollectionServerFacts.Validate(module, ledger, records);
        var racks = records.Where(record => record.Place == "rack").ToArray();
        if (racks.Length != module.Racks.Count) throw new InvalidOperationException("机房与保管机架数量不一致。");
        foreach (var reference in module.Racks)
        {
            var matching = racks.Where(record => record.Id == reference.RecordId).ToArray();
            if (matching.Length != 1 || !WorkroomStorageState.TryRackIndex(matching[0].Slot, out var index) ||
                index != reference.RackIndex || matching[0].Item.Nodes.Count == 0 ||
                matching[0].Item.Nodes[0].UniqueId != reference.UniqueId ||
                !ServerRoomMachine.TryDefinition(matching[0].Item.Identifier, out var definition) ||
                definition.Kind != reference.Kind || definition.Tier > ServerRoomState.HighestTier(module))
                throw new InvalidOperationException("机房机器引用、位置、身份或类型不一致。");
            if (reference.Kind == "mining" &&
                module.Maintenance.Single(item => item.UniqueId == reference.UniqueId).Tier != definition.Tier)
                throw new InvalidOperationException("机房维护记录的真实型号不一致。");
        }
    }
    internal void Apply(FormalStoragePublication proof) => driver.Storage.ApplyExternalPublication(proof);
    internal CashRepairOutcome Inspect(FormalStoragePublication proof) => driver.Storage.InspectForwardPublication(proof);
    internal void Refresh() => Storage.RefreshExternalPublication();
    internal bool RecordNight(int day, ServerRoomEconomy.DayResult result, IReadOnlyList<ServerRoomEconomy.MachineFact> machines) =>
        driver.CollectionBusiness.RecordNight(day, result, machines);
    internal void Wake() => BusinessRuntime.Wake();
    internal void Schedule(Func<bool> step) => BusinessWork.Schedule("server-room", step, delayMs: 50, intervalMs: 50);
    internal void CancelScheduled() => BusinessWork.Cancel("server-room");
    internal bool AssetsReadyForSleep() => driver.CollectionBusiness.BeforeSave() && !driver.Storage.Busy &&
        !driver.Storage.CandidateCleanupPending && Storage.PendingRecords.Count == 0 &&
        !driver.NpcCommerce.Pending && driver.ServerOrders.BeforeSave() &&
        driver.StoryTransfers.BeforeSave() && driver.LuoxiStory.BeforeSave() && driver.JiangbaiStory.BeforeSave() && driver.MysteriousContact.BeforeSave();
    internal void SleepRejected(string reason)
    {
#if FORMAL_DIAGNOSTICS
        PlayerHealthDiagnostics.SleepRejected(reason);
#endif
        try { OperationNotices.Show(LanguageText.Get("serverroom.daily.sleep_not_ready")); }
        catch (Exception failure) { Report("sleep-notice", failure); }
    }
    internal void SleepAccepted()
    {
#if FORMAL_DIAGNOSTICS
        PlayerHealthDiagnostics.SleepAccepted();
#endif
    }
    internal void Notice(ServerRoomEconomy.DayResult result)
    {
        Core.Debug($"[机房日结] 费用{result.Fees}；运行矿机{result.PaidRecords.Count}；欠费跳过{result.SkippedRecords.Count}；" +
            $"配置不可运行{result.UnavailableRecords.Count}；到期租约{result.ExpiredContracts.Count}。");
        driver.RoomAudio.DailyNotice(result.SkippedRecords.Count > 0, result.ExpiredContracts.Count > 0);
    }
    internal void Report(string stage, Exception error)
    { try { Core.Log?.Error("机房 " + stage + " 保留原状态：" + error); } catch { } }
}
