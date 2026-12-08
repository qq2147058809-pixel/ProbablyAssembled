using System;
using PCExpansion.Logic.Workroom;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TMPro;
using UnityEngine;

namespace PCExpansion;

/// <summary>The native power and module bays surround a record-backed research/production queue.</summary>
internal sealed partial class ProductionCycleDashboard
{
    private static List<ProductionCycleDashboard> visible = new();
    private readonly GameItem machine;
    private readonly MachineryText status, selection, preview, stats;
    private readonly MachineryButton primary;
    private readonly MachineryButton choose = null!, previousRecipe = null!, nextRecipe = null!, less = null!, more = null!, metal = null!, cancelScan = null!;
    private readonly MachineryButton[] decrease, increase, cancel;
    private readonly (TextMeshProUGUI Name, TextMeshProUGUI Progress, TextMeshProUGUI Yield)[] queue =
        new (TextMeshProUGUI, TextMeshProUGUI, TextMeshProUGUI)[ProductionRuntime.QueueCapacity];
    private WorkroomDriver? driver;
    private ProductionRuntime? runtime;
    private IReadOnlyList<ProductionRuntime.BatchView> displayedBatches = Array.Empty<ProductionRuntime.BatchView>();
    private long epoch, visit;
    private string selectedSample = "";
    private int selectedNativeId;
    private WeakReference<WorkroomDriver>? sampleOwner;
    private readonly HashSet<string> selectedIngots = new(StringComparer.Ordinal);
    internal bool BulkMelting => HasMetalBay && selectingMetal;
    internal int IngotCount => selectedIngots.Count;
    private bool selectingMetal, cachedMetalMode;
    private long pickerRevision = -1;
    private readonly HashSet<string> pickerCandidates = new(StringComparer.Ordinal);
    private int recipeIndex, quantity = 1;
    private float nextRefresh;
    private (long Revision, long Cash, int P, int E, int Q, IReadOnlyList<ProductionSupply> Supplies) shown;
    internal MachineryPanel Controls { get; }
    internal GameItem Machine => machine;
    private bool Former => machine.identifier == ProductionCycleMachine.FormerId;
    private bool HasMetalBay => Former || machine.identifier == ProductionCycleMachine.MillId;
    internal int DisplayedQuality => shown.Q;
    internal bool Scanner => machine.identifier == ProductionCycleMachine.ScannerId;
    private static MachineryText Label() => new MachineryText("", 7, HorizontalAlignmentOptions.Left, false)
        .SetFillWidth(false).SetColor(WorkroomPanelSkin.Ink);

    internal ProductionCycleDashboard(GameItem machine)
    {
        this.machine = machine;
        const int slots = ProductionRuntime.QueueCapacity;
        decrease = new MachineryButton[slots];
        increase = new MachineryButton[slots]; cancel = new MachineryButton[slots];
        status = Scanner ? Label() : null!; selection = Label(); preview = Label(); stats = Label();
        primary = new ProductionMachineButton(Scanner ? LanguageText.Get("production.cycle.start_scan") :
            LanguageText.Get("production.service.picker_confirm"), Start);
        if (Scanner)
        {
            choose = new ProductionMachineButton(LanguageText.Get("production.service.picker"), () => OpenPicker(false));
            cancelScan = new ProductionMachineButton(LanguageText.Get("production.cycle.cancel_scan"), CancelScan);
            Controls = BuildMachineLayout();
            return;
        }
        previousRecipe = new ProductionMachineButton("←", () => ChangeRecipe(-1), 20);
        nextRecipe = new ProductionMachineButton("→", () => ChangeRecipe(1), 20);
        less = new ProductionMachineButton("−", () => ChangeQuantity(-1), 20);
        more = new ProductionMachineButton("+", () => ChangeQuantity(1), 20);
        for (var i = 0; i < queue.Length; i++)
        {
            var index = i;
            decrease[i] = new ProductionMachineButton("−", () => Resize(index, -1), 17, 15);
            increase[i] = new ProductionMachineButton("+", () => Resize(index, 1), 17, 15);
            cancel[i] = new ProductionMachineButton("×", () => Cancel(index), 17, 15);
        }
        if (HasMetalBay)
            metal = new ProductionMachineButton(LanguageText.Get("production.cycle.load_metal"), () => OpenPicker(true));
        Controls = BuildMachineLayout();
    }
    internal void OnOpen()
    {
        var owner = WorkroomDriver.Current;
        if (owner == null) { OnClose(); return; }
        if (selectedSample.Length != 0 && (epoch != owner.Storage.State.Epoch || visit != owner.UiVisit ||
            !sampleOwner!.TryGetTarget(out var previous) || !ReferenceEquals(previous, owner))) selectedSample = "";
        driver = owner; runtime = null; epoch = owner.Storage.State.Epoch; visit = owner.UiVisit;
        if (BatchServiceWorkroomHost.IsHosted(machine)) owner.ShowRoomServiceWindow(machine.contentWindow);
        if (!visible.Contains(this)) visible = new List<ProductionCycleDashboard>(visible) { this };
        nextRefresh = Time.unscaledTime + .25f;
        if (Eligible) Bind();
    }
    private bool Eligible => driver!.CanUseBatchService(machine) && ProductionCycleMachine.CanOperate(machine);
    private void Bind()
    {
        runtime = new ProductionRuntime(driver!, machine);
        pickerRevision = -1;
        Refresh();
    }
    private bool SameVisit => driver != null && ReferenceEquals(driver, WorkroomDriver.Current) &&
        driver.Storage.State.Epoch == epoch && driver.UiVisit == visit;
    internal object? DisplaySession => SameVisit ? runtime : null;
    internal bool Current => runtime != null && SameVisit && machine.contentWindow?.IsVisible() == true && Eligible;
    private void OpenPicker(bool forMetal)
    {
        if (!Current) return;
        selectingMetal = forMetal;
        if (forMetal) selectedIngots.Clear();
        driver!.ShowProductionPicker(this);
    }
    internal bool Contains(PlacementCandidate candidate) => selectingMetal ? selectedIngots.Contains(candidate.Id) : candidate.Id == selectedSample;
    internal bool ListsCandidate(PlacementCandidate candidate)
    {
        if (pickerRevision != driver!.Storage.State.Revision || cachedMetalMode != selectingMetal)
        {
            pickerCandidates.Clear();
            foreach (var record in selectingMetal ? runtime!.MetalCandidates() : runtime!.Candidates())
                pickerCandidates.Add(record.Id);
            pickerRevision = driver.Storage.State.Revision; cachedMetalMode = selectingMetal;
        }
        return pickerCandidates.Contains(candidate.Id);
    }
    private static string QualityHint(ProductionRecipe recipe, int quality) =>
        LanguageText.Get("production.cycle.scan_quality", recipe.BrokenScanQuality, quality);
    private string InputFailure(string reason, WorkroomItemCodec.Snapshot? sample) =>
        reason == "waiting" && Scanner && sample != null && ProductionRuntime.ScanRecipe(sample, out var recipe)
            ? QualityHint(recipe, MachineryHelper.GetCurrentQualityBonus(machine)) : ProductionCycleMachine.ReasonText(reason);
    internal string Reason(PlacementCandidate candidate)
    {
        if (!Current || candidate.Origin != PlacementSource.Box) return LanguageText.Get("production.cycle.box_only");
        if (ListsCandidate(candidate))
        {
            if (Scanner && candidate.Item.Broken && ProductionRuntime.ScanRecipe(candidate.Item, out var recipe) &&
                DisplayedQuality < recipe.BrokenScanQuality) return QualityHint(recipe, DisplayedQuality);
            return "";
        }
        return selectingMetal
            ? LanguageText.Get("production.cycle.invalid_metal") : ProductionCycleMachine.ReasonText("unsupported");
    }
    internal void Toggle(PlacementCandidate candidate)
    {
        if (!Current) return;
        if (!selectingMetal && candidate.Origin == PlacementSource.Box && selectedSample != candidate.Id)
        { SelectSample(candidate.Id); return; }
        var reason = Reason(candidate);
        if (reason.Length != 0) { driver!.Storage.NotifyText(reason); return; }
        if (selectingMetal)
        {
            if (!selectedIngots.Add(candidate.Id)) selectedIngots.Remove(candidate.Id);
        }
        else selectedSample = "";
        Refresh();
    }
    internal bool ConfirmPicker()
    {
        if (!Current) return false;
        if (!BulkMelting) return true;
        if (selectedIngots.Count == 0)
        { driver!.Storage.NotifyText(LanguageText.Get("production.cycle.invalid_metal")); return false; }
        var before = runtime!.Read().MetalPoints;
        if (!runtime.TryLoadMetals(selectedIngots.ToArray(), out var reason))
        {
            driver!.Storage.NotifyText(ProductionCycleMachine.ReasonText(reason));
            return false;
        }
        selectedIngots.Clear();
        var balance = runtime.Read().MetalPoints;
        driver!.Storage.NotifyText(LanguageText.Get("production.cycle.metal_added", balance - before, balance));
        Refresh();
        return true;
    }
    internal bool SelectSample(string recordId)
    {
        if (!Current || !Scanner) return false;
        var record = driver!.Storage.State.Find(recordId);
        var reason = "unsupported";
        if (record is not { Place: "box" } || !runtime!.CanSelectSample(record.Item, out reason))
        { driver.Storage.NotifyText(InputFailure(reason, record?.Item)); return false; }
        selectedSample = record.Id;
        selectedNativeId = record.Item.Nodes[0].UniqueId;
        sampleOwner = new WeakReference<WorkroomDriver>(driver);
        Refresh();
        return true;
    }
    private WorkroomStorageState.Record? SelectedSource()
    {
        if (selectedSample.Length == 0) return null;
        var record = driver!.Storage.State.Find(selectedSample);
        if (record is { Place: "box" } && record.Item.Nodes[0].UniqueId == selectedNativeId) return record;
        selectedSample = "";
        return null;
    }
    internal bool MeltOne(string recordId)
    {
        if (!Current || !HasMetalBay) return false;
        if (!runtime!.TryLoadMetal(recordId, out var reason))
        { driver!.Storage.NotifyText(ProductionCycleMachine.ReasonText(reason)); return false; }
        Refresh();
        return true;
    }
    private void TogglePower()
    {
        if (!Current || Scanner) return;
        if (!runtime!.TrySetPower(!runtime.Read().PowerOn, out var reason))
            driver!.Storage.NotifyText(ProductionCycleMachine.ReasonText(reason));
        Refresh();
    }
    private void ChangeRecipe(int offset)
    {
        if (!Current) return;
        var recipes = runtime!.Recipes;
        if (recipes.Count == 0) return;
        recipeIndex = (recipeIndex + offset + recipes.Count) % recipes.Count; quantity = 1; Refresh();
    }
    private void ChangeQuantity(int offset)
    {
        if (!Current) return;
        var recipes = runtime!.Recipes;
        if (recipes.Count == 0) return;
        quantity = Math.Max(1, Math.Min(recipes[recipeIndex].BatchLimit, quantity + offset)); Refresh();
    }
    private void Start()
    {
        if (!Current) return;
        var reason = "";
        var success = Scanner ? runtime!.TryStartScan(SelectedSource()?.Id ?? "", out reason) :
            runtime!.Recipes.Count > 0 && runtime.TryEnqueue(runtime.Recipes[recipeIndex].OutputId, quantity, out reason);
        if (!success)
        {
            if (!Scanner && runtime!.Recipes.Count == 0) { driver!.Storage.NotifyText(LanguageText.Get("production.cycle.no_recipes")); Refresh(); return; }
            driver!.Storage.NotifyText(Scanner ? InputFailure(reason, driver.Storage.State.Find(selectedSample)?.Item) : ProductionCycleMachine.ReasonText(reason));
        }
        else
        {
            selectedSample = "";
            driver!.RoomAudio.Play(machine.identifier switch
            {
                ProductionCycleMachine.ScannerId => "scanner_start",
                ProductionCycleMachine.FormerId => "former_queue",
                ProductionCycleMachine.MillId => "mill_queue",
                ProductionCycleMachine.PackagerId => "packager_queue",
                _ => throw new InvalidOperationException("Unknown production machine: " + machine.identifier)
            });
        }
        Refresh();
    }
    private void CancelScan()
    {
        if (!Current) return;
        if (!runtime!.TryCancel("scan", out var reason)) driver!.Storage.NotifyText(ProductionCycleMachine.ReasonText(reason));
        Refresh();
    }
    private void Cancel(int index)
    {
        if (!Current) return;
        if (index < displayedBatches.Count && !runtime!.TryCancel(displayedBatches[index].Id, out var reason))
            driver!.Storage.NotifyText(ProductionCycleMachine.ReasonText(reason));
        Refresh();
    }
    private void Resize(int index, int offset)
    {
        if (!Current) return;
        if (index < displayedBatches.Count)
        {
            var batch = displayedBatches[index];
            if (!runtime!.TryResize(batch.Id, batch.Count + offset, out var reason))
                driver!.Storage.NotifyText(ProductionCycleMachine.ReasonText(reason));
        }
        Refresh();
    }
    private void Refresh()
    {
        if (!Current) return;
        var quality = MachineryHelper.GetCurrentQualityBonus(machine);
        var view = runtime!.Read(quality);
        ProductionCycleMachine.RefreshPower(machine); ProductionCycleMachine.SyncLock(machine, view.Locked);
        if (Scanner) SetText(status, view.Summary.Length == 0 ? LanguageText.Get(view.CanAdvance ? "production.cycle.working" : "production.cycle.ready") : ProductionCycleMachine.ReasonText(view.Summary));
        if (Scanner)
        {
            var sample = SelectedSource();
            SetText(selection, view.Sample?.DisplayName ?? sample?.Item.DisplayName ?? LanguageText.Get("production.cycle.no_sample"));
            var selected = sample != null && ProductionCatalog.TryFind(sample.Item.Identifier.EndsWith("_broken", StringComparison.Ordinal)
                ? sample.Item.Identifier.Substring(0, sample.Item.Identifier.Length - 7) : sample.Item.Identifier, out var recipe) ? recipe : null;
            SetText(preview, view.SampleName.Length == 0
                ? selected == null ? "" : LanguageText.Get("production.cycle.scan_preview", selected.ScanFee, selected.ScanWorkPoints,
                    sample!.Item.Broken ? selected.BrokenScanQuality : 0)
                : LanguageText.Get("production.cycle.scan_progress", view.SampleName, view.Progress, view.Required));
            if (sample != null && view.Sample == null && runtime.CanSelectSample(sample.Item, out _)) primary.Enable(); else primary.Disable();
            if (view.SampleName.Length != 0 && !view.Locked) cancelScan.Enable(); else cancelScan.Disable();
        }
        else
        {
            var recipes = runtime.Recipes;
            recipeIndex = recipes.Count == 0 ? 0 : Math.Min(recipeIndex, recipes.Count - 1);
            var recipe = recipes.Count == 0 ? null : recipes[recipeIndex];
            if (recipe != null) quantity = Math.Max(1, Math.Min(quantity, recipe.BatchLimit));
            var detail = "";
            if (recipe != null)
            {
                var available = recipe.Materials.Count == 0 ? null : runtime.AvailableMaterials();
                var inputs = string.Join(" / ", recipe.Materials.Select(material =>
                {
                    var required = material.Value * quantity;
                    var missing = required - available![material.Key];
                    var name = ProductionSupplyVisitors.Name(material.Key) + " ×" + required;
                    return missing > 0 ? name + " (" + LanguageText.Get("production.cycle.shortage", missing) + ")" : name;
                }));
                var materials = HasMetalBay
                    ? LanguageText.Get("production.cycle.materials", inputs.Length == 0 ? "—" : inputs, recipe.MetalPoints * quantity)
                    : LanguageText.Get("production.cycle.solid_materials", inputs);
                var yield = ProductionProgress.Yield(recipe.BaseYieldPercent, quality);
                detail = LanguageText.Get("production.cycle.former_order_summary", quantity, recipe.ProcessFee * quantity, recipe.WorkPoints * quantity)
                    + "\n" + materials + "\n" + LanguageText.Get("production.cycle.former_yield", yield);
            }
            PaintRecipe(recipe, view.Summary.Length == 0 ? detail : ProductionCycleMachine.ReasonText(view.Summary));
            if (BlueprintsOpen) ShowBlueprintPage(recipes, quality);
        }
        RefreshMachineStatus(view, quality);
        displayedBatches = view.Queue;
    }

    private void PaintRecipe(ProductionRecipe? recipe, string detail)
    {
        blueprintIcon.sprite = ItemSprites.Get(recipe?.OutputId);
        blueprintIcon.transform.parent.gameObject.SetActive(recipe != null);
        SetText(selection, recipe == null ? LanguageText.Get("production.cycle.no_recipes") : OutputName(recipe.OutputId));
        preview.SetText(detail);
    }

    private void RefreshMachineStatus(ProductionRuntime.View view, int quality)
    {
        for (var i = 0; !Scanner && i < queue.Length; i++)
        {
            var exists = i < view.Queue.Count;
            queue[i].Name.gameObject.SetActive(exists);
            queue[i].Progress.gameObject.SetActive(exists);
            queue[i].Yield.gameObject.SetActive(exists);
            foreach (var button in new[] { decrease[i], increase[i], cancel[i] })
                if (exists) button.Show(); else button.Hide();
            if (!exists) continue;
            var batch = view.Queue[i];
            var percent = batch.Started ? batch.YieldPercent : ProductionProgress.Yield(ProductionCatalog.Find(batch.RecipeId).BaseYieldPercent, quality);
            queue[i].Name.text = LanguageText.Get("production.cycle.batch", OutputName(batch.RecipeId), batch.Count);
            queue[i].Progress.text = batch.Progress + "/" + batch.Required;
            queue[i].Yield.text = LanguageText.Get("production.cycle.former_yield", percent);
            if (batch.Started) { decrease[i].Disable(); increase[i].Disable(); cancel[i].Disable(); }
            else { decrease[i].Enable(); increase[i].Enable(); cancel[i].Enable(); }
        }
        var machineStats = LanguageText.Get("production.cycle.stats", ProductionCycleMachine.WorkPoints(machine),
            MachineryHelper.GetMachinePowerUsage(machine), quality);
        if (!Scanner && view.Queue.Count > 0 && view.Queue[0].Started)
        {
            var head = view.Queue[0];
            var percent = head.Required > 0 ? (int)(100L * head.Progress / head.Required) : 0;
            machineStats = LanguageText.Get("production.cycle.former_stats_progress", machineStats, head.Progress, head.Required, percent);
        }
        if (Scanner) SetText(stats, machineStats); else stats.SetText(machineStats);
        RefreshMachineLayout(view);
        shown = (driver!.Storage.State.Revision, NativeGameAccess.ExistingStore!.GetCash(), MachineryHelper.GetCurrentPerformanceBonus(machine),
            machine.GetTagReadonly("TOTAL_PERCENTAGE_POWER_BONUS_INT").GetInt(), quality, ProductionCatalog.Supplies);
    }
    // Native MachineryText sizes to its natural text width. Wrap using its actual
    // font metrics so translated previews cannot expand the machine off screen.
    private static void SetText(MachineryText label, string value)
    {
        var text = label.handler.GetComponentInChildren<TextMeshProUGUI>(true);
        var result = new StringBuilder(); var line = "";
        foreach (var character in value)
        {
            if (character == '\n') { result.Append(character); line = ""; continue; }
            if (line.Length > 0 && text.GetPreferredValues(line + character).x > 180)
            { result.Append('\n'); line = ""; }
            result.Append(character); line += character;
        }
        label.SetText(result.ToString());
    }
    private static string OutputName(string id) => WorkroomComponentTemplates.TryPart(id, out _, out _, out _)
        ? WorkroomComponentParts.PartName(WorkroomComponentTemplates.Definition(id))
        : ComponentItemText.Name(ComponentCatalog.Find(id) ?? throw new InvalidOperationException("生产产物目录未注册。"));
    internal static void Tick(WorkroomDriver owner, bool activeRegion)
    {
        if (visible.Count == 0) return;
        if (!activeRegion) { Release(owner); return; }
        var now = Time.unscaledTime;
        foreach (var panel in visible)
        {
            if (now < panel.nextRefresh) continue;
            panel.nextRefresh = now + .25f;
            if (!panel.SameVisit || panel.machine.contentWindow?.IsVisible() != true) { panel.OnClose(); continue; }
            if (!panel.Eligible)
            {
                // Retire this picker binding while the native window waits for the machine to unlock.
                panel.runtime = null; continue;
            }
            if (panel.runtime == null) { panel.Bind(); continue; }
            var key = (owner.Storage.State.Revision, NativeGameAccess.ExistingStore!.GetCash(), MachineryHelper.GetCurrentPerformanceBonus(panel.machine),
                panel.machine.GetTagReadonly("TOTAL_PERCENTAGE_POWER_BONUS_INT").GetInt(), MachineryHelper.GetCurrentQualityBonus(panel.machine), ProductionCatalog.Supplies);
            if (key != panel.shown) panel.Refresh();
        }
    }
    internal static void Release(WorkroomDriver owner)
    {
        if (visible.Count == 0) return;
        var remaining = new List<ProductionCycleDashboard>(visible.Count);
        foreach (var panel in visible)
        {
            if (ReferenceEquals(panel.driver, owner)) panel.Unbind();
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
        runtime = null; driver = null;
        displayedBatches = Array.Empty<ProductionRuntime.BatchView>();
        // An unstarted scan remains a box selection. OnOpen checks its owner/visit
        // and SelectedSource checks the physical item before display or Start.
        selectedIngots.Clear(); selectingMetal = false;
    }
}