using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using TMPro;
using UnityEngine;

namespace PCExpansion;

// Native Hide (including GameItem.CloseContentWindow) deactivates the window root
// even when it bypasses closeCallback. Hiding just an ancestor keeps the window open.
internal sealed class MachineDashboardWindow : MonoBehaviour
{
    private Action closed = null!;
    // The managed machine factory can be prepared independently of Unity's component APIs.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Attach(PixelWindow window, Action opened, Action onClosed)
    {
        window.handler.gameObject.AddComponent<MachineDashboardWindow>().closed = onClosed;
        window.openCallback += opened;
    }
    private void OnDisable()
    {
        if (!gameObject.activeSelf) closed();
    }
}

// The main window belongs to the native machine. Both inventories stay in its
// storage graph while the temporary, read-only item picker is open.
internal sealed class BatchServiceDashboard
{
    private static List<BatchServiceDashboard> visible = new();
    private static readonly BatchServiceAction[] modes = { BatchServiceAction.Shallow, BatchServiceAction.Deep, BatchServiceAction.Repair };
    private readonly GameItem machine;
    private readonly MachineryText title, counts, cost, materialText, message;
    private readonly MachineryButton process, clear, modeButton;
    private bool repairMode, displayAvailable;
    private readonly MachineryButton[] rows = new MachineryButton[5], remove = new MachineryButton[5];
    private BatchServiceOperation? operation;
    private WorkroomDriver? driver;
    private long epoch, visit;
    private float nextRefresh;
    private (long Revision, long Benefits, long Cash, int Fee, bool Powered, bool Deep) resources;
    internal MachineryPanel Controls { get; }
    internal GameItem Machine => machine;
    private static string Text(string key, params object[] args) => LanguageText.Get("production.service." + key, args);
    private static MachineryText Label(string value = "") =>
        new MachineryText(value, 7, HorizontalAlignmentOptions.Left, false).SetFillWidth(false).SetColor(WorkroomPanelSkin.Ink);

    internal BatchServiceDashboard(GameItem machine)
    {
        this.machine = machine;
        title = Label(Text("pending_items") + "   0/5");
        var actions = MachineryStack.Horizontal(modeButton = new ProductionMachineButton(Text("mode_split"), SwitchMode),
            new ProductionMachineButton(Text("picker"), Pick),
            clear = new ProductionMachineButton(Text("clear"), () => { if (Current) { operation!.Clear(); Refresh(); } }));
        var queue = new MachineryStack(vertical: true, gap: 2);
        for (var i = 0; i < rows.Length; i++)
        {
            var index = i;
            rows[i] = new ProductionMachineButton("", () => Cycle(index), 162, 15);
            remove[i] = new ProductionMachineButton("×", () =>
            {
                if (Current && index < operation!.Selected.Count) Toggle(operation.Selected[index].Candidate);
            }, 17, 15);
            rows[i].Hide(); remove[i].Hide();
            var slot = MachineryStack.Horizontal(rows[i], remove[i]);
            // Reserve the row even when its buttons are hidden, so selecting items
            // doesn't move the result summary, process button or adjacent picker.
            slot.ResizePixels(0, 15);
            queue.Add(slot);
        }
        // The same native intake as the adjacent bays supplies the inset and skin.
        var intake = new MachineryIntake(queue, vents: false, styleInventories: false);
        counts = Label(Text("summary", 0, 0));
        var summary = MachineryStack.Horizontal(title, counts).SetMainAlign(MachineryStack.Align.Start);
        cost = Label(); materialText = Label(); message = Label();
        process = new ProductionMachineButton(Text("process"), Process, 64);
        process.Disable(); clear.Disable();
        foreach (var detail in new[] { cost, materialText, message }) detail.handler.gameObject.SetActive(false);
        var footer = MachineryStack.Vertical(cost, materialText, message, process)
            .SetAlign(MachineryStack.Align.Start).SetMainAlign(MachineryStack.Align.End);
        var stack = MachineryStack.Vertical(intake, summary, actions, footer)
            .SetAlign(MachineryStack.Align.Start).SetStretch(footer);
        Controls = MachineHelper.Panel(Text("processing_bay"), stack, "control").SetMinWidth(198);
    }
    internal void OnOpen()
    {
        if (BatchServiceWorkroomHost.IsHosted(machine)) WorkroomDriver.Current?.ShowRoomServiceWindow(machine.contentWindow);
        Controls.handler.image.raycastTarget = true;
        if (!visible.Contains(this)) visible = new List<BatchServiceDashboard>(visible) { this };
        nextRefresh = Time.unscaledTime + .4f;
        Bind();
    }
    internal static void Tick(WorkroomDriver owner, bool activeRegion)
    {
        if (visible.Count == 0) return;
        if (!activeRegion) { Release(owner); return; }
        var now = Time.unscaledTime;
        // Opening or closing a window publishes a new list. Callbacks cannot change this traversal.
        foreach (var panel in visible)
        {
            if (now < panel.nextRefresh) continue;
            panel.nextRefresh = now + .4f;
            if (panel.machine.contentWindow?.IsVisible() != true || panel.driver != null && !panel.SameVisit)
            { panel.OnClose(); continue; }
            if (panel.operation == null) { panel.Bind(); continue; }
            if (!BatchServiceMachine.CanOperate(panel.machine))
            {
                // A native lock retires the old picker, but the still-open window can bind again.
                panel.operation = null; panel.displayAvailable = false; continue;
            }
            panel.displayAvailable = owner.CanUseBatchService(panel.machine);
            if (panel.displayAvailable && panel.operation!.Selected.Count > 0 && panel.resources != panel.ReadResources()) panel.Refresh();
        }
    }
    internal static void Release(WorkroomDriver owner)
    {
        if (visible.Count == 0) return;
        var remaining = new List<BatchServiceDashboard>(visible.Count);
        foreach (var panel in visible)
        {
            if (panel.driver == null || ReferenceEquals(panel.driver, owner)) panel.Unbind();
            else remaining.Add(panel);
        }
        visible = remaining;
    }
    internal void OnClose()
    {
        if (visible.Contains(this)) visible = visible.Where(panel => panel != this).ToList();
        Unbind();
    }
    private void Unbind()
    {
        nextRefresh = float.PositiveInfinity;
        operation = null; driver = null; displayAvailable = false;
    }
    private void Bind()
    {
        var owner = WorkroomDriver.Current;
        driver = owner;
        operation = null; displayAvailable = false;
        if (owner == null) return;
        epoch = owner.Storage.State.Epoch; visit = owner.UiVisit;
        if (!owner.CanUseBatchService(machine) || !BatchServiceMachine.CanOperate(machine)) return;
        displayAvailable = true;
        operation = new BatchServiceOperation(owner, machine);
        Refresh();
    }
    private bool SameVisit => driver != null && ReferenceEquals(driver, WorkroomDriver.Current) &&
        driver.Storage.State.Epoch == epoch && driver.UiVisit == visit;
    internal object? DisplaySession => displayAvailable && SameVisit ? operation : null;
    internal bool Current => operation != null && SameVisit && driver!.CanUseBatchService(machine) &&
        machine.contentWindow?.IsVisible() == true && BatchServiceMachine.CanOperate(machine);
    internal static BatchServiceDashboard? ForMachine(GameItem machine) => visible.Find(panel => panel.Current && ReferenceEquals(panel.machine, machine));
    internal static BatchServiceDashboard? DropTarget(WorkroomDriver owner, Transform hit) =>
        visible.Find(panel => ReferenceEquals(panel.driver, owner) && panel.Current && hit.IsChildOf(panel.machine.contentWindow.rectTransform));

    internal void QueueNative(GameItem item)
    {
        if (!Current) return;
        Queue(driver!.Placement.NativeCandidate(item));
    }
    internal void Queue(PlacementCandidate? candidate)
    {
        if (!Current) return;
        if (candidate == null) { driver!.Storage.Notify("source_changed"); return; }
        if (!Contains(candidate)) Toggle(candidate);
    }
    private void Pick()
    {
        if (operation == null && (driver == null || SameVisit) && visible.Contains(this) && machine.contentWindow?.IsVisible() == true) Bind();
        if (!Current) return;
        displayAvailable = true;
        driver!.OpenBatchService(this);
    }
    internal bool Contains(PlacementCandidate candidate) =>
        operation?.Selected.Any(e => e.Candidate.Id == candidate.Id) == true;
    private BatchServiceAction PickerAction => repairMode ? BatchServiceAction.Repair : BatchServiceAction.Shallow;
    private void SwitchMode()
    {
        if (!Current) return;
        repairMode = !repairMode;
        modeButton.SetText(repairMode ? Text("mode_repair") : Text("mode_split"));
    }
    internal int Priority(PlacementCandidate candidate)
    {
        if (operation?.Supports(candidate, PickerAction) != true) return 2;
        var root = candidate.Item.Nodes[0];
        return repairMode || root.Machine?.Parts.Count > 0 || root.Composition?.Count > 0 || root.SlotItems.Count > 0 ? 0 : 1;
    }
    internal string Reason(PlacementCandidate candidate) =>
        Contains(candidate) || operation?.Supports(candidate, PickerAction) == true ? "" : Text("unsupported");
    internal void Toggle(PlacementCandidate candidate)
    {
        if (!Current) return;
        if (!operation!.TryToggle(candidate, PickerAction, out var reason)) driver!.Storage.NotifyText(Text(reason));
        Refresh();
    }
    private void Cycle(int index)
    {
        if (!Current || index >= operation!.Selected.Count) return;
        var entry = operation.Selected[index];
        for (var offset = 1; offset < modes.Length; offset++)
        {
            var next = modes[((int)entry.Action + offset) % modes.Length];
            if (!operation.Supports(entry.Candidate, next)) continue;
            operation.SetAction(entry.Candidate.Id, next, out _);
            Refresh(); break;
        }
    }
    private void Process()
    {
        if (!Current) return;
        var summary = counts.GetText();
        var split = operation!.Selected.Any(entry => entry.Action != BatchServiceAction.Repair);
        var repair = operation.Selected.Any(entry => entry.Action == BatchServiceAction.Repair);
        var result = operation.Process();
        if (result == BatchServiceOutcome.Committed)
        {
            if (Current)
            {
                if (split) driver!.RoomAudio.Play("disassemble", allowBatch: false);
                if (repair) driver!.RoomAudio.Play("repair_complete", allowBatch: false);
                var notice = operation.LastReason.Length == 0 ? Text("done") : LanguageText.Get("production.service.committed_with_warning");
                driver!.Storage.NotifyText(notice + " · " + summary);
                Refresh();
            }
        }
        else if (Current)
        {
            Refresh();
            if (operation.LastReason.Length > 0) SetReason(operation.LastReason);
        }
    }
    private static void Set(MachineryText label, string value)
    { if (label.GetText() != value) label.SetText(value); }
    private static void SetDetail(MachineryText label, string value)
    {
        var show = value.Length > 0;
        if (label.handler.gameObject.activeSelf != show) label.handler.gameObject.SetActive(show);
        Set(label, value);
    }
    private void SetReason(string reason) =>
        SetDetail(message, reason.Length == 0 || reason == "empty" ? "" : Text(reason));
    private static void Allow(MachineryButton button, bool enabled)
    { if (enabled) button.Enable(); else button.Disable(); }
    private (long, long, long, int, bool, bool) ReadResources() =>
        (driver!.Storage.State.Revision, driver.CollectionEffects.Current.BenefitsRevision,
         NativeGameAccess.ExistingStore?.GetCash() ?? 0, BatchServiceMachine.PowerCost(machine),
         BatchServiceMachine.CanPower(machine), BatchServiceMachine.HasDeepModule(machine));
    private void Refresh()
    {
        resources = ReadResources();
        var entries = operation!.Selected;
        var view = operation.Preview();
        Set(title, Text("pending_items") + "   " + entries.Count + "/5");
        Set(counts, Text("summary", view.OutputCount, entries.Count(e => e.Action == BatchServiceAction.Repair)));
        SetDetail(cost, entries.Count > 0 ? Text("cost", view.RepairFee, view.PowerFee, view.TotalFee) : "");
        SetDetail(materialText, view.Materials.Count == 0 ? "" : Text("materials", string.Join(" · ",
            view.Materials.Select(pair => LanguageText.Get("material." + pair.Key) + " ×" + pair.Value))));
        SetReason(view.Reason);
        Allow(process, view.Allowed); Allow(clear, entries.Count > 0);
        for (var i = 0; i < rows.Length; i++)
        {
            var hidden = i >= entries.Count;
            if (rows[i].isHidden != hidden) { rows[i].SetHidden(hidden); remove[i].SetHidden(hidden); }
            if (hidden) continue;
            var entry = entries[i];
            var caption = Text(entry.Action switch { BatchServiceAction.Repair => "repair", BatchServiceAction.Deep => "deep", _ => "shallow" });
            var name = entry.Candidate.Item.DisplayName;
            var row = caption + " · " + WorkroomPanelSkin.Escape(name);
            if (rows[i].text != row) rows[i].SetText(row);
            rows[i].description = name + " · " + entry.Candidate.SourceName + " · #" + entry.Candidate.Item.Nodes[0].UniqueId;
            Allow(rows[i], modes.Any(mode => mode != entry.Action && operation.Supports(entry.Candidate, mode)));
        }
    }
}
