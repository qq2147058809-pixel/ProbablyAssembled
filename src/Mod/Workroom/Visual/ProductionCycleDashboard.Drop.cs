using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;

namespace PCExpansion;

internal sealed class MachineDropBody : MonoBehaviour
{
    internal string RecordId = "";
    internal string Identifier = "";
}

// A drop selects an ordinary box sample; only the explicit research button
// starts custody. Ingot drops call the same production command as the picker.
internal sealed partial class ProductionCycleDashboard
{
    internal static bool AcceptsDrop(string id, bool includePackager) =>
        BatchServiceWorkroomHost.IsMachine(id) && (includePackager || id != ProductionCycleMachine.PackagerId);
    internal static ProductionCycleDashboard? DropTarget(WorkroomDriver owner, Vector2 point, out BatchServiceDashboard? service, bool openBody = true, bool includePackager = false)
    {
        service = null;
        var events = EventSystem.current;
        if (!OwnedUiCleanup.IsAlive(events) || !events.isActiveAndEnabled) return null;
        var hits = new List<RaycastResult>();
        events.RaycastAll(new PointerEventData(events) { position = point }, hits);
        foreach (var hit in hits)
        {
            var target = hit.gameObject;
            if (!OwnedUiCleanup.IsAlive(target) || DragVisual(target)) continue;
            // Only the topmost actual UI surface owns the drop. A covered bay
            // must not consume an item through another window or dialog.
            foreach (var panel in visible)
            {
                if (!panel.Current || !ReferenceEquals(panel.driver, owner)) continue;
                if (AcceptsDrop(panel.machine.identifier, includePackager) && target.transform.IsChildOf(panel.machine.contentWindow.rectTransform)) return panel;
            }
            service = BatchServiceDashboard.DropTarget(owner, target.transform);
            if (service != null || !openBody) return null;
            GameItem? machine = null;
            var room = target.GetComponentInParent<MachineDropBody>();
            if (room != null)
            {
                if (AcceptsDrop(room.Identifier, includePackager) && BatchServiceWorkroomHost.Open(owner, room.RecordId))
                    machine = BatchServiceWorkroomHost.RoomMachine(room.RecordId);
            }
            else
            {
                // Native render nodes already identify the item under this hit.
                // An unrelated container drop must not enumerate any inventories.
                var item = target.GetComponentInParent<TreeNodeRender>()?.FindParentElement<GameItemElement>();
                if (item != null && AcceptsDrop(item.identifier, includePackager) &&
                    target.transform.IsChildOf(item.rectTransform))
                    machine = item;
                if (machine != null && owner.CanUseBatchService(machine) && !machine.contentWindow.IsVisible())
                    machine.contentWindow.Show(point, Vector2.zero);
            }
            if (machine == null) return null;
            service = BatchServiceDashboard.ForMachine(machine);
            return visible.Find(panel => panel.Current && ReferenceEquals(panel.machine, machine));
        }
        return null;
    }
    internal static bool IsEquipment(string id) => BatchServiceWorkroomHost.AcceptsIdentifier(id) && !BatchServiceWorkroomHost.IsMachine(id);
    internal static GameInventory EquipmentBay(GameItem machine, GameItem item) => item.IsTag("power_source_item") ?
        MachineHelper.GetBatterySlot(machine) : MachineHelper.GetModuleInv(machine);
    private static bool DragVisual(GameObject target)
    {
        static bool Within(GameObject hit, RectTransform? rect) => OwnedUiCleanup.IsAlive(rect) && hit.transform.IsChildOf(rect!);
        var drag = ItemMouseDragHandler.current;
        if (drag != null && drag.Native().isDragging && drag.Native().currentItem is { } item && !item.IsDestroyed() &&
            (Within(target, item.rectTransform) || Within(target, item.fakeMiddle?.rectTransform))) return true;
        var group = ItemMultiSelectHandler.current;
        return group != null && (int)group.Native().state == 5 && group.Native().selectedItems != null &&
            group.Native().selectedItems.Any(item => item != null && !item.IsDestroyed() && Within(target, item.rectTransform));
    }
    private bool DropAllowed(WorkroomItemCodec.Snapshot item)
    {
        if (!Current || driver!.Storage.Busy || !WorkroomNativeContext.InventoryTransferAllowed()) return false;
        var reason = "unsupported";
        var allowed = Scanner ? runtime!.CanSelectSample(item, out reason) : HasMetalBay && runtime!.CanLoadMetal(item, out reason);
        if (!allowed) driver.Storage.NotifyText(InputFailure(reason, item));
        return allowed;
    }
    internal bool DropNative(GameItem item)
    {
        if (!Current || !NativeInventoryAccess.CanTransfer(item)) return false;
        var snapshot = WorkroomItemCodec.Capture(item);
        if (!DropAllowed(snapshot)) return false;
        var storedId = driver!.Storage.AcquireNative(item, notifyStored: Scanner);
        if (storedId == null) return false;
        var success = Scanner ? SelectSample(storedId) : MeltOne(storedId);
        if (!success) driver.Storage.NotifyText(LanguageText.Get("production.cycle.input_kept_in_box"));
        return success;
    }
    internal void ReportKeptInput(int nativeId)
    {
        if (Current && driver!.Storage.State.Items.Any(record => record.Place == "box" && record.Item.Nodes[0].UniqueId == nativeId))
            driver.Storage.NotifyText(LanguageText.Get("production.cycle.input_kept_in_box"));
    }
    // Return means this drop surface owned the gesture, including a refusal.
    // Refused drops never fall through to an unrelated native/workroom target.
    internal static bool TryDropStored(WorkroomDriver owner, Vector2 point, IReadOnlyList<string> ids, long epoch)
    {
        var record = ids.Count == 1 ? owner.Storage.State.Find(ids[0]) : null;
        var turbo = record != null && ProductionCycleMachine.IsTurboTool(record.Item.Identifier);
        var equipment = record != null && IsEquipment(record.Item.Identifier);
        var panel = DropTarget(owner, point, out var service, includePackager: turbo || equipment);
        if (panel == null && service == null) return false;
        owner.UiState.MarkConsumed();
        if (ids.Count != 1)
        { owner.Storage.NotifyText(LanguageText.Get("workroom.mat.single")); return true; }
        if (owner.Storage.State.Epoch != epoch || record == null || record.Place is not ("box" or "room"))
        { owner.Storage.Notify("source_changed"); return true; }
        var machine = service?.Machine ?? panel!.Machine;
        if (turbo)
        {
            if (owner.Storage.Busy || !WorkroomNativeContext.InventoryTransferAllowed() || !ProductionCycleMachine.IsMachine(machine.identifier))
            { owner.Storage.Notify("invalid_position"); return true; }
            var candidate = WorkroomItemCodec.Restore(record.Item);
            var tool = (GameItemElement)candidate.Root;
            try { ProductionCycleMachine.UseTurbo(owner, machine, tool, record); }
            finally
            {
                if (tool.IsDestroyed()) candidate.Native.Destroyed.Add(tool);
                WorkroomItemCodec.Destroy(candidate);
            }
            return true;
        }
        if (equipment)
        {
            var hostId = BatchServiceWorkroomHost.RecordFor(machine);
            if (hostId == null && record.Item.Identifier == "module_bay_expansion_kit")
            {
                BatchServiceWorkroomHost.ExpandShopMachine(owner, machine, record, epoch);
                return true;
            }
            var installed = hostId != null ? BatchServiceWorkroomHost.TryInstallFromRecord(owner, hostId, record.Id) :
                owner.Placement.InstallEquipment(machine, record, epoch);
            if (!installed) owner.Storage.Notify("invalid_position");
            return true;
        }
        if (service != null)
        {
            service.Queue(owner.Placement.FromRecord(record, epoch));
            return true;
        }
        if (!panel!.DropAllowed(record.Item)) return true;
        if (!panel.Scanner)
        {
            // Room records and box records are consumed in one production
            // after-image; no preliminary move can strand a rejected ingot.
            panel.MeltOne(record.Id); return true;
        }
        if (record.Place == "room" && !owner.Placement.StoreRoom(record.Id, epoch)) return true;
        if (!panel.SelectSample(record.Id)) owner.Storage.NotifyText(LanguageText.Get("production.cycle.input_kept_in_box"));
        return true;
    }
}
