using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace PCExpansion;

// A room record remains the sole stored asset. Its live native projection owns
// the real power/module inventories until it is captured or safely retired.
internal sealed class BatchServiceWorkroomHost
{
    private static readonly List<BatchServiceWorkroomHost> live = new();
    internal static bool CreatingWindow { get; private set; }
    private readonly WorkroomDriver driver;
    private readonly PlayerStore owner;
    private readonly string run, id;
    private readonly int slot;
    private readonly long epoch;
    private readonly WorkroomItemCodec.Candidate candidate;
    private WorkroomItemCodec.Snapshot published;
    private WorkroomItemCodec.Snapshot? pending;
    private bool closing, syncing, editing;
    private readonly Action<GameItem, GameInventory, SlotMarker> changed;
    private readonly Action onClosed;
    private GameItem Root => candidate.Root;
    private bool Current => !closing && ReferenceEquals(WorkroomDriver.Current, driver) && driver.Enabled &&
        ReferenceEquals(NativeGameAccess.ExistingStore, owner) && owner.runID == run && owner.saveSlotId == slot &&
        driver.Storage.SessionMatches(owner) && driver.Storage.State.Epoch == epoch &&
        driver.Storage.State.Find(id) is { Place: "room" } record && IsMachine(record.Item.Identifier) &&
        record.Item.Nodes[0].UniqueId == Root.uniqueId;

    private BatchServiceWorkroomHost(WorkroomDriver driver, WorkroomStorageState.Record record, WorkroomItemCodec.Candidate candidate)
    {
        this.driver = driver; this.candidate = candidate; id = record.Id; published = record.Item;
        owner = NativeGameAccess.ExistingStore ?? throw new InvalidOperationException("工作间设备没有当前会话。");
        run = owner.runID; slot = owner.saveSlotId; epoch = driver.Storage.State.Epoch;
        changed = (_, _, _) => { if (!editing && !closing && !driver.Storage.Busy) Flush(); };
        onClosed = () => { if (!closing) Flush(); };
    }
    // IDs registered by this game's ModuleDirectory as universal modules/nodes.
    // Learning is an instance feature of these same modules, not another item ID.
    private static readonly HashSet<string> universalItems = new(StringComparer.Ordinal)
    {
        "blank_module", "system_module_performance", "system_module_efficiancy", "system_module_quality",
        "system_module_overclock", "system_module_eco", "system_module_fineness", "system_module_streamlining",
        "system_module_ruined", "system_module_corrupt", "system_uncapped_neural_core", "system_capped_neural_core",
        "node_small", "node_medium", "module_bay_expansion_kit"
    };
    internal static bool IsMachine(string identifier) => identifier == BatchServiceMachine.Id || ProductionCycleMachine.IsMachine(identifier);
    internal static bool AcceptsIdentifier(string identifier) => universalItems.Contains(identifier) || ProductionCycleMachine.IsMachine(identifier) || identifier is BatchServiceMachine.Id or BatchServiceMachine.DeepModuleId or
        "energy_credit" or "energy_credit_breeder" or "energy_credit_ext" or "energy_credit_dis" or "energy_credit_hyp" or "current_converter";
    internal static bool IsHosted(GameItem machine) => live.Any(host => ReferenceEquals(host.Root, machine) && host.Current);
    internal static PixelWindow? HostedWindow => live.LastOrDefault(host => host.Current && host.Root.contentWindow.IsVisible())?.Root.contentWindow;
    internal static GameItem? RoomMachine(string id) => live.Find(host => host.id == id && host.Current)?.Root;
    internal static string? RecordFor(GameItem machine) => live.Find(host => ReferenceEquals(host.Root, machine) && host.Current)?.id;
    internal static bool HasOpenWindow(WorkroomDriver driver) => live.Any(host => ReferenceEquals(host.driver, driver) && host.Current && host.Root.contentWindow.IsVisible());

    internal static bool Open(WorkroomDriver driver, string recordId)
    {
        var record = driver.Storage.State.Find(recordId);
        if (!driver.Enabled || !WorkroomNativeContext.InventoryTransferAllowed() || driver.Storage.Busy ||
            record is not { Place: "room" } || !IsMachine(record.Item.Identifier)) return false;
        var existing = live.FirstOrDefault(host => ReferenceEquals(host.driver, driver) && host.id == recordId && host.Current);
        if (existing != null)
        {
            var visible = false;
            try { existing.Root.contentWindow.Show(Input.mousePosition, Vector2.zero); visible = existing.Root.contentWindow.IsVisible(); return visible; }
            finally { if (!visible) existing.Close(false); }
        }
        if (!CloseAll(driver)) return false;
        WorkroomItemCodec.Candidate native;
        CreatingWindow = true;
        try { native = WorkroomItemCodec.Restore(record.Item); }
        finally { CreatingWindow = false; }
        var host = new BatchServiceWorkroomHost(driver, record, native);
        var attached = false; var opened = false;
        try
        {
            if (!ReferenceEquals(driver.Storage.State.Find(recordId), record)) return false;
            live.Add(host); host.Attach(true); attached = true;
            native.Root.contentWindow.Show(Input.mousePosition, Vector2.zero);
            opened = native.Root.contentWindow.IsVisible(); return opened;
        }
        finally
        {
            if (!opened) { if (attached) host.Close(false); else WorkroomItemCodec.Destroy(native); }
        }
    }
    // Called only at the real EndDay/EndNight boundary, never by a preview refresh.
    internal static void PrepareHostedNight()
    {
        var driver = WorkroomDriver.Current;
        if (driver == null || !driver.Enabled || driver.Storage.Busy) return;
        foreach (var record in driver.Storage.State.RoomItems.Where(value => ProductionCycleMachine.IsMachine(value.Item.Identifier)).ToArray())
        {
            var host = live.FirstOrDefault(value => ReferenceEquals(value.driver, driver) && value.id == record.Id && value.Current);
            if (host == null)
            {
                WorkroomItemCodec.Candidate native;
                CreatingWindow = true;
                try { native = WorkroomItemCodec.Restore(record.Item); }
                catch (Exception error)
                {
                    ProductionNightHooks.ReportMachineFailure(driver, "恢复", record.Item.Nodes[0].UniqueId, error);
                    continue;
                }
                finally { CreatingWindow = false; }
                host = new BatchServiceWorkroomHost(driver, record, native);
                live.Add(host);
                try { host.Attach(true); }
                catch (Exception error)
                {
                    ProductionNightHooks.ReportMachineFailure(driver, "连接设备", native.Root.uniqueId, error);
                    host.CloseNight(false);
                    continue;
                }
            }
            try { ProductionCycleMachine.RefreshPower(host.Root); }
            catch (Exception error) { ProductionNightHooks.ReportMachineFailure(driver, "读取电源", host.Root.uniqueId, error); }
        }
    }
    internal static List<GameItem> AppendHostedItems(List<GameItem> items)
    {
        var seen = new HashSet<GameItem>(items);
        foreach (var host in live.Where(value => value.Current && ProductionCycleMachine.IsMachine(value.Root.identifier)))
        {
            if (seen.Add(host.Root)) items.Add(host.Root);
            foreach (var inventory in new GameInventory[] { MachineHelper.GetBatterySlot(host.Root), MachineHelper.GetModuleInv(host.Root) })
                foreach (var child in inventory.childItems)
                    if (seen.Add(child)) items.Add(child);
        }
        return items;
    }
    internal static void CycleHosted()
    {
        foreach (var host in live.Where(value => ProductionCycleMachine.IsMachine(value.Root.identifier)).ToArray())
            if (host.Current) ProductionCycleMachine.Cycle(host.Root);
    }
    internal static void CompleteHostedNight()
    {
        var driver = WorkroomDriver.Current;
        if (driver == null) return;
        foreach (var host in live.Where(value => ReferenceEquals(value.driver, driver) && ProductionCycleMachine.IsMachine(value.Root.identifier)).ToArray())
            host.CloseNight(true);
    }
    private void CloseNight(bool save)
    {
        var identity = Root.uniqueId;
        try { Close(save); }
        catch (Exception error) { ProductionNightHooks.ReportMachineFailure(driver, "关闭设备", identity, error); }
    }
    private void Attach(bool attach)
    {
        var inventories = new GameInventory[] { MachineHelper.GetBatterySlot(Root), MachineHelper.GetModuleInv(Root) };
        foreach (var inventory in inventories)
        {
            if (attach)
            {
                inventory.onSlotAddItemEndFunc += changed; inventory.onSlotRemoveItemEndFunc += changed;
                inventory.onSlotChangeAmountItemFunc += changed;
            }
            else
            {
                inventory.onSlotAddItemEndFunc -= changed; inventory.onSlotRemoveItemEndFunc -= changed;
                inventory.onSlotChangeAmountItemFunc -= changed;
            }
        }
        if (attach) { Root.contentWindow.closeCallback += onClosed; driver.Storage.State.Changed += StorageChanged; }
        else { Root.contentWindow.closeCallback -= onClosed; driver.Storage.State.Changed -= StorageChanged; }
    }
    private void StorageChanged()
    {
        if (closing || syncing || editing) return;
        var record = driver.Storage.State.Find(id);
        if (!Current || record == null) { Close(false); return; }
        if (ReferenceEquals(record.Item, pending)) { published = record.Item; pending = null; return; }
        // A room move keeps the same snapshot. An independent item replacement,
        // rotation or withdrawal retires this projection before it can overwrite it.
        if (!ReferenceEquals(record.Item, published)) Close(false);
    }
    private WorkroomItemCodec.Snapshot Capture()
    {
        var snapshot = WorkroomItemCodec.Capture(Root, out var nodes);
        candidate.Nodes = nodes; // Removed modules must never remain in the destruction list.
        return snapshot;
    }
    private bool Flush() => FlushProjection(null);

    private bool FlushProjection(Action<Exception>? reportBoundary)
    {
        if (!Current) return false;
        if (syncing || editing) return true;
        var complete = false;
        Exception? boundaryError = null;
        var ran = driver.Storage.TryRunCommand(() =>
        {
            syncing = true;
            try
            {
                var state = driver.Storage.State; var record = state.Find(id)!; var revision = state.Revision;
                WorkroomItemCodec.Snapshot snapshot;
                try { snapshot = Capture(); }
                catch (Exception error) when (reportBoundary != null) { boundaryError = error; return; }
                if (!Current || !ReferenceEquals(state.Find(id), record)) return;
                if (WorkroomItemCodec.Equivalent(snapshot, record.Item)) { published = record.Item; complete = true; return; }
                pending = snapshot;
                var next = state.Items.Select(value => value.Id == id ? WorkroomStorageState.Copy(value, item: snapshot) : value).ToList();
                var proof = driver.Storage.PrepareExternalReplacement(next, epoch, revision);
                driver.Storage.CommitExternalPublication(proof);
                if (reportBoundary == null) state.RefreshExternalPublication();
                else boundaryError = state.RefreshProductionNotification();
                published = snapshot; pending = null; complete = true;
            }
            finally { syncing = false; }
        });
        if (boundaryError != null) { reportBoundary!(boundaryError); return complete; }
        if (!ran || !complete) throw new InvalidOperationException("工作间设备状态未能保存到原记录。");
        return true;
    }
    internal static void FlushMachine(GameItem machine)
    {
        var host = live.Find(value => ReferenceEquals(value.Root, machine));
        if (host?.Current == true) host.Flush();
    }
    internal static void FlushProductionCycle(GameItem machine, Action<Exception> reportBoundary)
    {
        var host = live.Find(value => ReferenceEquals(value.Root, machine));
        if (host?.Current == true) host.FlushProjection(reportBoundary);
    }
    internal static bool FlushAll(WorkroomDriver driver)
    {
        foreach (var host in live.Where(value => ReferenceEquals(value.driver, driver)).ToArray())
            if (host.Current && !host.Flush()) return false;
        return true;
    }
    internal static bool FlushForPlacement(WorkroomStorage storage)
    {
        foreach (var host in live.Where(value => ReferenceEquals(value.driver.Storage, storage)).ToArray())
            if (host.Current && !host.Flush()) return false;
        return true;
    }
    internal static void IncludeState(GameItem machine, List<WorkroomStorageState.Record> next) =>
        IncludeState(machine, next, reportCapture: false);

    internal static Exception? IncludeState(GameItem machine, List<WorkroomStorageState.Record> next, bool reportCapture)
    {
        var host = live.FirstOrDefault(value => ReferenceEquals(value.Root, machine));
        if (host == null) return null;
        if (!host.Current) throw new InvalidOperationException("工作间设备原记录已经变化。");
        var index = next.FindIndex(value => value.Id == host.id);
        if (index < 0) throw new InvalidOperationException("拆修结果缺少正在使用的设备原件。");
        try { host.pending = host.Capture(); }
        catch (Exception error) when (reportCapture) { return error; }
        next[index] = WorkroomStorageState.Copy(next[index], item: host.pending);
        return null;
    }
    internal static bool CloseAll(WorkroomDriver driver)
    {
        foreach (var host in live.Where(value => ReferenceEquals(value.driver, driver)).ToArray()) host.Close(true);
        return true;
    }
    private void Close(bool save)
    {
        if (closing) return;
        var cleanup = new OwnedUiCleanup();
        if (save && Current) cleanup.Run("service-host.flush", () => Flush());
        closing = true;
        cleanup.Run("service-host.detach", () => Attach(false)); live.Remove(this);
        cleanup.Run("service-host.hide", () => Root.contentWindow.Hide());
        // Capture the current live graph, even if a module left immediately
        // before an independent storage publication retired this host.
        if (candidate.SameOwner) cleanup.Run("service-host.capture-nodes", () => Capture());
        cleanup.Run("service-host.destroy", () => WorkroomItemCodec.Destroy(candidate));
        cleanup.ThrowIfFailed();
    }

    internal static bool TryInstallActive(WorkroomDriver driver, string sourceId)
    {
        var host = live.FirstOrDefault(value => ReferenceEquals(value.driver, driver) && value.Current && value.Root.contentWindow.IsVisible());
        return host != null && TryInstallFromRecord(driver, host.id, sourceId);
    }
    private static bool AcceptsExpansion(GameItem kit, GameItem machine) =>
        !MachineHelper.GetModuleInv(machine).IsInsertLocked() && kit.mayItemTargetItemFunc != null &&
        kit.canItemTargetItemFunc != null && kit.onItemTargetItemFunc != null &&
        kit.mayItemTargetItemFunc.InvokeAllReduce(kit, machine, InvokeFuncExtensions.BoolReduceOR) &&
        kit.canItemTargetItemFunc.InvokeAllReduce(kit, machine, InvokeFuncExtensions.BoolReduceOR);

    internal static void ExpandShopMachine(WorkroomDriver driver, GameItem machine, WorkroomStorageState.Record source, long epoch)
    {
        var storage = driver.Storage;
        var state = storage.State;
        var accepted = false;
        bool CurrentSource() => state.Epoch == epoch && driver.CanUseBatchService(machine) &&
            NativeInventoryAccess.CanTransfer(machine) && ReferenceEquals(state.Find(source.Id), source);
        if (source.Item.Identifier == "module_bay_expansion_kit" && CurrentSource())
            storage.TryRunCommand(() =>
            {
                var kit = WorkroomItemCodec.Restore(source.Item);
                try
                {
                    if (!AcceptsExpansion(kit.Root, machine) || !CurrentSource()) return;
                    var afterUse = state.Items.Where(record => record.Id != source.Id).ToList();
                    var removal = storage.PrepareExternalReplacement(afterUse, epoch, state.Revision);
                    accepted = true;
                    Exception? failure = null;
                    try { kit.Root.onItemTargetItemFunc.Invoke(kit.Root, machine); }
                    catch (Exception error) { failure = error; }
                    var consumed = ((GameItemElement)kit.Root).IsDestroyed();
                    if (consumed) kit.Native.Destroyed.Add(kit.Root);
                    // Tinkerer can retain the original kit. An uncertain native use is retired once.
                    if ((consumed || failure != null) && state.Epoch == epoch)
                    {
                        storage.CommitExternalPublication(removal);
                        var notification = state.RefreshProductionNotification();
                        if (notification != null)
                        {
                            Core.Log?.Error("店内设备扩容已交接，库存通知失败：" + notification);
                            storage.NotifyText(LanguageText.Get("collection.ui.committed_with_warning"));
                        }
                    }
                    if (failure != null)
                    {
                        Core.Log?.Error("店内设备扩容回调异常，本次套件交接已结束：" + failure);
                        if (state.Epoch == epoch) storage.Notify("failed");
                    }
                }
                finally { WorkroomItemCodec.Destroy(kit); }
            });
        if (!accepted && state.Epoch == epoch) storage.Notify("invalid_position");
    }
    internal static bool TryInstallFromRecord(WorkroomDriver driver, string machineId, string sourceId)
    {
        var host = live.FirstOrDefault(value => ReferenceEquals(value.driver, driver) && value.id == machineId && value.Current);
        var source = driver.Storage.State.Find(sourceId);
        if (host == null || source == null || source.Id == machineId || source.Place is not ("room" or "box") ||
            !AcceptsIdentifier(source.Item.Identifier) || IsMachine(source.Item.Identifier)) return false;
        var success = false;
        driver.Storage.TryRunCommand(() =>
        {
            var native = WorkroomItemCodec.Restore(source.Item);
            FormalStoragePublication? proof = null;
            var attempted = false;
            var expansion = source.Item.Identifier == "module_bay_expansion_kit";
            host.editing = true;
            try
            {
                if (!host.Current || !ReferenceEquals(driver.Storage.State.Find(sourceId), source)) return;
                var revision = driver.Storage.State.Revision;
                var consumed = true;
                if (expansion)
                {
                    if (!AcceptsExpansion(native.Root, host.Root)) return;
                    attempted = true;
                    native.Root.onItemTargetItemFunc.Invoke(native.Root, host.Root);
                    consumed = ((GameItemElement)native.Root).IsDestroyed();
                    // The returned native callback can consume the kit itself.
                    // Its candidate still owns cleanup of any remaining nodes.
                    if (consumed) native.Native.Destroyed.Add(native.Root);
                }
                else
                {
                    var target = native.Root.IsTag("power_source_item") ? (GameInventory)MachineHelper.GetBatterySlot(host.Root) : MachineHelper.GetModuleInv(host.Root);
                    var marker = target.TryFindOneValidInventorySlot(native.Root);
                    if (marker == null || !marker.IsValid() || marker.targetItem != null || !host.Current || !ReferenceEquals(driver.Storage.State.Find(sourceId), source)) return;
                    attempted = true;
                    if (marker.TryAcceptOnce(-1) != 1) throw new InvalidOperationException("工作间设备未接受已预检的电源或模组。");
                }
                var next = driver.Storage.State.Items.Where(value => !consumed || value.Id != sourceId).ToList();
                IncludeState(host.Root, next);
                proof = driver.Storage.PrepareExternalReplacement(next, host.epoch, revision);
                driver.Storage.ApplyExternalPublication(proof); host.published = host.pending!; host.pending = null; success = true;
            }
            finally
            {
                host.editing = false;
                if (expansion) WorkroomItemCodec.Destroy(native);
                if (!success)
                {
                    var committed = proof != null && driver.Storage.InspectForwardPublication(proof) == PCExpansion.Logic.Workroom.CashRepairOutcome.Committed;
                    if (committed) { host.published = driver.Storage.State.Find(machineId)!.Item; success = true; }
                    else
                    {
                        // The sidecar still owns both original records. Retire the
                        // private native projection, including an accepted temporary child.
                        if (!expansion && native.Root.parentInventory == null) WorkroomItemCodec.Destroy(native);
                        if (attempted) host.Close(false);
                    }
                }
            }
        });
        return success;
    }
    internal static bool TryUnloadItem(WorkroomDriver driver, GameItem item, Action? consume = null)
    {
        var host = live.FirstOrDefault(value => ReferenceEquals(value.driver, driver) && value.Current && value.Root.contentWindow.IsVisible() &&
            (ReferenceEquals(item.parentInventory, MachineHelper.GetBatterySlot(value.Root)) ||
                ReferenceEquals(item.parentInventory, MachineHelper.GetModuleInv(value.Root))));
        if (host == null) return false;
        consume?.Invoke();
        var power = ReferenceEquals(item.parentInventory, MachineHelper.GetBatterySlot(host.Root));
        var index = item.parentInventory.childItems.IndexOf(item);
        if (!TryUnloadToBox(driver, host.id, power, index)) driver.Storage.Notify("failed");
        return true;
    }
    internal static bool TryUnloadToBox(WorkroomDriver driver, string machineId, bool powerSlot, int moduleIndex = 0)
    {
        var host = live.FirstOrDefault(value => ReferenceEquals(value.driver, driver) && value.id == machineId && value.Current);
        if (host == null) return false;
        var success = false;
        driver.Storage.TryRunCommand(() =>
        {
            var inventory = powerSlot ? (GameInventory)MachineHelper.GetBatterySlot(host.Root) : MachineHelper.GetModuleInv(host.Root);
            var item = inventory.childItems.ElementAtOrDefault(moduleIndex);
            if (item == null || inventory.IsRemoveLocked() || item.IsTag("ITEM_BEHIND_LOCK_TAG") || !GeneralHelper.IsItemOwned(item)) return;
            var snapshot = WorkroomItemCodec.Capture(item, out var nodes);
            var detached = new WorkroomItemCodec.Candidate { Root = item, Nodes = nodes };
            FormalStoragePublication? proof = null;
            var attempted = false;
            host.editing = true;
            try
            {
                var revision = driver.Storage.State.Revision;
                if (!host.Current) return;
                attempted = true;
                inventory.Expel(item);
                if (item.parentInventory != null) throw new InvalidOperationException("工作间设备未释放待存入箱子的原件。");
                var next = driver.Storage.State.Items.Concat(new[] { new WorkroomStorageState.Record { Place = "box", Item = snapshot } }).ToList();
                IncludeState(host.Root, next);
                proof = driver.Storage.PrepareExternalReplacement(next, host.epoch, revision);
                driver.Storage.ApplyExternalPublication(proof); host.published = host.pending!; host.pending = null; success = true;
            }
            finally
            {
                host.editing = false;
                if (!success)
                {
                    success = proof != null && driver.Storage.InspectForwardPublication(proof) == PCExpansion.Logic.Workroom.CashRepairOutcome.Committed;
                    if (success) { host.published = driver.Storage.State.Find(machineId)!.Item; host.pending = null; }
                    else if (attempted) host.Close(false);
                }
                if (item.parentInventory == null) WorkroomItemCodec.Destroy(detached);
            }
        });
        return success;
    }
}
