using System;
using PCExpansion.Presentation.Workroom;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using PCExpansion.Logic.Workroom;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace PCExpansion;

// An owner-local foldout. Selection and preference writes run only on clicks.
internal sealed class WorkroomAutoFillUi
{
    private readonly WorkroomUiState uiState;
    private readonly WorkroomUiContext context;
    private readonly WorkroomAssemblyWindow owner;
    private PlacementRuntime Placement => owner.Placement;
    private readonly Canvas canvas;
    private readonly TMP_FontAsset font;
    private readonly string family, savedKey;
    private readonly bool machine;
    private GameObject layer = null!, popup = null!;
    internal readonly GameObject FillButton;
    private GameObject foldedFill = null!;
    private GameObject minimum = null!, maximum = null!, preference = null!, quantity = null!, source = null!, vram = null!, ram = null!, disk = null!;
    private readonly List<GameObject> counts = new();
    private TextMeshProUGUI hint = null!;
    private AutoFillSolver.Options options = new();
    private long epoch;
    private bool Open => layer != null && owner.Open && layer.activeSelf;
    internal static string FontText => string.Join("", new[] { "filter", "minimum", "maximum", "economic", "performance",
        "quantity_min", "quantity_full", "quantity_custom", "source_both", "source_room", "source_box", "vram", "ram", "disk",
        "capacity", "count", "fold_hint", "power_hint", "incomplete", "none", "changed" }.Select(k => AutoFillPlanner.Text(k, 0, 0, 0))) + "T0123456789GB—/";

    internal WorkroomAutoFillUi(Canvas canvas, WorkroomAssemblyWindow owner, TMP_FontAsset font, string family, bool machine)
    {
        context = canvas.GetComponent<WorkroomUiOwner>().Context;
        uiState = owner.UiState; this.canvas = canvas; this.owner = owner; this.font = font; this.family = family; this.machine = machine;
        savedKey = (machine ? "machine." : "component.") + family;
        var fillX = machine ? 261 : 272; var fillWidth = machine ? 100 : 110;
        var toggle = Button(owner.Root.transform, "FillFilter", 176, 392, machine ? 80 : 90, Toggle);
        WorkroomPanelSkin.Style(toggle, WorkroomPanelSkin.SkinStyle.Ghost, true);
        Set(toggle, AutoFillPlanner.Text("filter"));
        FillButton = Button(owner.Root.transform, "AutoFill", fillX, 392, fillWidth, Fill);
        Set(FillButton, WorkroomComponentTemplates.Text("auto_fill"));
    }
    private GameObject? capacityMenu;

    private GameObject Capacity(string name, long[] values, Action<long> select)
    {
        GameObject? choices = null;
        return Button(popup.transform, name, 0, 0, 246, () =>
        {
            if (choices != null)
            {
                capacityMenu = choices;
                choices.transform.SetAsLastSibling();
                choices.SetActive(true);
                return;
            }
            choices = WorkroomPanelSkin.Panel(popup, name + "Options", 8, 4, 512, 172, WorkroomPanelSkin.Paper, 6);
            capacityMenu = choices;
            choices.GetComponent<Image>().raycastTarget = true;
            for (var i = 0; i < values.Length; i++)
            {
                var value = values[i];
                var choice = Button(choices.transform, "Capacity" + i, 8 + i % 4 * 125, 8 + i / 4 * 38, 118, () =>
                {
                    if (Open && epoch == Placement.Storage.State.Epoch)
                    {
                        select(value);
                        Placement.Preferences.Remember(savedKey, options, true);
                        RenderSettings();
                    }
                    choices.SetActive(false);
                });
                Set(choice, value == 0 ? LanguageText.Get("workroom.capacity.any") : value + " GB");
            }
        });
    }

    private void EnsurePopup()
    {
        if (layer != null) return;
        var fillX = machine ? 261 : 272; var fillWidth = machine ? 100 : 110;
        layer = UiElements.New("FillFilterLayer", owner.Root.transform); UiElements.Stretch(layer);
        var dim = UiElements.Image(layer.transform, "Dim", new Color(.039f,.055f,.047f,.45f), false);
        UiElements.Place(dim.gameObject, 0, 0, 720, 424);
        // Own the complete outside-click gesture, as the storage filter does.
        var blocker = UiElements.Image(layer.transform, "DismissFillFilter", Color.clear, true);
        UiElements.Place(blocker.gameObject, -8192, -8192, 16384, 16384);
        var dismiss = blocker.gameObject.AddComponent<Button>();
        dismiss.targetGraphic = blocker; dismiss.transition = Selectable.Transition.None;
        dismiss.navigation = new Navigation { mode = Navigation.Mode.None };
        dismiss.onClick.AddListener(NativeGameAccess.Action(context.Bind(() => CloseActive(uiState))));
        popup = WorkroomPanelSkin.Panel(layer, "FillFilterPopup", 176, 200, 528, 190, new Color(.110f,.149f,.133f,1), 8);
        popup.GetComponent<Image>().raycastTarget = true;
        minimum = Option("Minimum", () => { options.Minimum = options.Minimum % 5 + 1; options.Maximum = Math.Max(options.Minimum, options.Maximum); });
        maximum = Option("Maximum", () => { options.Maximum = options.Maximum % 5 + 1; options.Minimum = Math.Min(options.Minimum, options.Maximum); });
        preference = Option("Preference", () => options.Performance = !options.Performance);
        quantity = Option("Quantity", () => options.Quantity = (options.Quantity + 1) % 3);
        source = Option("Source", () => options.Source = (options.Source + 1) % 3);
        vram = Capacity("Vram", new long[] { 0, 4, 8, 12, 16, 24, 32, 48, 64, 96 }, value => options.Vram = value);
        ram = Capacity("Ram", new long[] { 0, 4, 8, 16, 24, 32, 48, 64, 96, 128, 192, 256, 384 }, value => options.Ram = value);
        disk = Capacity("Disk", new long[] { 0, 256, 512, 1024, 2048, 4096, 8192 }, value => options.Disk = value);
        foreach (var kind in AutoFillPlanner.Kinds(family, machine))
            counts.Add(Option("Count_" + kind, () => options.Counts[kind] =
                (options.Counts.GetValueOrDefault(kind, DefaultCount(kind)) + 1) % (AutoFillPlanner.Maximum(family, machine, kind) + 1)));
        hint = Label("Hint"); hint.text = AutoFillPlanner.Text(!machine && family == "psu" ? "power_hint" : "fold_hint");
        var foldedToggle = Button(layer.transform, "CloseFillFilter", 176, 392, machine ? 80 : 90, Toggle);
        WorkroomPanelSkin.Style(foldedToggle, WorkroomPanelSkin.SkinStyle.Ghost, true);
        Set(foldedToggle, AutoFillPlanner.Text("filter"));
        WorkroomPanelSkin.Selected(foldedToggle, true);
        foldedFill = Button(layer.transform, "FillFiltered", fillX, 392, fillWidth, Fill);
        Set(foldedFill, WorkroomComponentTemplates.Text("auto_fill"));
        layer.SetActive(false);
    }
    private GameObject Button(Transform parent, string name, float x, float y, float width, Action click)
    {
        var button = WorkroomPanelSkin.Button(canvas, parent, name, "", font, 12, click);
        UiElements.Place(button, x, y, width, 26); WorkroomPanelSkin.Style(button, WorkroomPanelSkin.SkinStyle.Ghost); return button;
    }
    private GameObject Option(string name, Action edit) => Button(popup.transform, name, 0, 0, 246, () =>
    {
        if (!Open || epoch != owner.Placement.Storage.State.Epoch) { CloseActive(uiState); return; }
        edit();
        Placement.Preferences.Remember(savedKey, options, true); RenderSettings();
    });
    private TextMeshProUGUI Label(string name)
    {
        var label = UiElements.Text(popup.transform, name, "", font, 11, true);
        WorkroomPanelSkin.Label(label, 10.5f, .5f); label.richText = false;
        label.enableWordWrapping = true; label.alignment = TextAlignmentOptions.TopLeft; return label;
    }
    private static string CapacityText(string kind, long value) => value == 0 ? kind + " · " + LanguageText.Get("workroom.capacity.any") : AutoFillPlanner.Text("capacity", kind, value);
    private static void Set(GameObject button, string text) => button.GetComponentInChildren<TextMeshProUGUI>().text = text;
    private int DefaultCount(string kind) => machine && family == "motherboard" && kind == "ssd" ? 0 : 1;
    private void Load()
    {
        epoch = owner.Placement.Storage.State.Epoch; options = Placement.Preferences.Get(savedKey);
        if (!machine)
        {
            if (family != "gpu") options.Vram = 0;
            if (family != "ram") options.Ram = 0;
            if (family != "ssd") options.Disk = 0;
        }
    }
    private void Toggle()
    {
        if (Open) { CloseActive(uiState); return; }
        if (!owner.Open || (global::ItemMouseDragHandler.current?.Native().isDragging ?? false)) return;
        CloseActive(uiState); EnsurePopup(); Load(); Show();
    }
    private void Show()
    {
        if (capacityMenu != null) capacityMenu.SetActive(false);
        uiState.ActiveAutoFill = this; uiState.AutoFillPointerOwned = true; uiState.AutoFillNeutralFrames = 0;
        layer.SetActive(true); layer.transform.SetAsLastSibling(); owner.Root.transform.SetAsLastSibling();
        uiState.PreviewSlot = null; RenderSettings();
    }
    private void RenderSettings()
    {
        foldedFill.GetComponent<Button>().interactable = CanFill(uiState, family, machine, epoch);
        Set(minimum, AutoFillPlanner.Text("minimum", options.Minimum)); Set(maximum, AutoFillPlanner.Text("maximum", options.Maximum));
        Set(preference, AutoFillPlanner.Text(options.Performance ? "performance" : "economic"));
        Set(quantity, AutoFillPlanner.Text(new[] { "quantity_min", "quantity_full", "quantity_custom" }[options.Quantity]));
        Set(source, AutoFillPlanner.Text(new[] { "source_both", "source_room", "source_box" }[options.Source]));
        Set(vram, CapacityText(AutoFillPlanner.Text("vram"), options.Vram));
        Set(ram, CapacityText(AutoFillPlanner.Text("ram"), options.Ram));
        Set(disk, CapacityText(AutoFillPlanner.Text("disk"), options.Disk));
        UiElements.Place(minimum, 12, 10, 246, 26); UiElements.Place(maximum, 270, 10, 246, 26);
        UiElements.Place(preference, 12, 42, 246, 26); UiElements.Place(quantity, 270, 42, 246, 26);
        UiElements.Place(source, 12, 74, 504, 26);
        var extra = new List<GameObject>();
        vram.SetActive(machine || family == "gpu"); ram.SetActive(machine || family == "ram"); disk.SetActive(machine || family == "ssd");
        foreach (var item in new[] { vram, ram, disk }) if (item.activeSelf) extra.Add(item);
        var kinds = AutoFillPlanner.Kinds(family, machine);
        for (var i = 0; i < counts.Count; i++)
        {
            counts[i].SetActive(options.Quantity == 2);
            if (options.Quantity != 2) continue;
            Set(counts[i], AutoFillPlanner.Text("count", AutoFillPlanner.Name(family, machine, kinds[i]), options.Counts.GetValueOrDefault(kinds[i], DefaultCount(kinds[i]))));
            extra.Add(counts[i]);
        }
        for (var i = 0; i < extra.Count; i++) UiElements.Place(extra[i], 12 + i % 2 * 258, 106 + i / 2 * 32, 246, 26);
        var layout = WorkroomViewLayout.PopupLayout(extra.Count);
        UiElements.Place(hint.gameObject, 12, layout.HintY, 504, 34);
        UiElements.Place(popup, 176, layout.Top, 528, layout.Height);
        var text = FontText + string.Join("", counts.Select(b => b.GetComponentInChildren<TextMeshProUGUI>().text));
        UiFonts.Require((text) + (text));
    }
    internal static bool CanFill(WorkroomUiState uiState, string family, bool machine, long epoch) =>
        uiState.Ready(epoch) &&
        (machine ? uiState.BodyTier(family) : uiState.BoardTier(family)) > 0;
    private void Fill()
    {
        if (!owner.Open || !CanFill(uiState, family, machine, owner.Placement.Storage.State.Epoch)) return;
        if (!Open) Load();
        if (epoch != owner.Placement.Storage.State.Epoch) { CloseActive(uiState); return; }
        // Missing stock does not veto compatible placements into the other slots.
        // Report missing requirements without opening the settings foldout.
        var plan = Placement.PreviewAutoFill(family, machine, epoch, options);
        if (plan.CanFill && Placement.ConfirmAutoFill(plan.Token, true))
        {
            if (plan.Complete) { CloseActive(uiState); return; }
            owner.Placement.Storage.NotifyText(PlacementPresentation.JoinMessages(PlacementAdapter.Text("partial_filled", plan.AddedCount), plan.Messages));
            return;
        }
        var message = plan.CanFill ? AutoFillPlanner.Text("changed") : plan.Complete ? AutoFillPlanner.Text("none") :
            PlacementPresentation.JoinMessages(AutoFillPlanner.Text("incomplete"), plan.Messages);
        owner.Placement.Storage.NotifyText(message);
    }
    internal static bool CloseActive(WorkroomUiState uiState)
    {
        var current = uiState.ActiveAutoFill; if (current == null) return false;
        uiState.AutoFillPointerOwned = true; uiState.AutoFillNeutralFrames = 0; uiState.AutoFillInputFrame = Time.frameCount;
        OwnedUiCleanup.Deactivate(current.layer); uiState.ActiveAutoFill = null; return true;
    }
    internal static void CloseFor(WorkroomUiState uiState, WorkroomAssemblyWindow window)
    {
        if (uiState.ActiveAutoFill != null && ReferenceEquals(uiState.ActiveAutoFill.owner, window)) CloseActive(uiState);
    }
    internal static bool OwnsInput(WorkroomUiState uiState)
    {
        if (uiState.ActiveAutoFill != null)
        {
            if (!uiState.ActiveAutoFill.Open || uiState.ActiveAutoFill.epoch != uiState.ActiveAutoFill.owner.Placement.Storage.State.Epoch) CloseActive(uiState);
            else return true;
        }
        if (!uiState.AutoFillPointerOwned || uiState.AutoFillInputFrame == Time.frameCount) return uiState.AutoFillPointerOwned;
        uiState.AutoFillInputFrame = Time.frameCount;
        var neutral = !Input.anyKey && Input.compositionString.Length == 0;
        for (var i = 0; i < 7; i++) neutral &= !Input.GetMouseButton(i) && !Input.GetMouseButtonDown(i) && !Input.GetMouseButtonUp(i);
        uiState.AutoFillNeutralFrames = neutral ? uiState.AutoFillNeutralFrames + 1 : 0;
        if (uiState.AutoFillNeutralFrames >= 2) uiState.AutoFillPointerOwned = false;
        return uiState.AutoFillPointerOwned;
    }
    internal static bool AllowsButton(WorkroomUiState uiState, GameObject button) => !OwnsInput(uiState) ||
        (uiState.ActiveAutoFill != null && button.transform.IsChildOf(uiState.ActiveAutoFill.layer.transform));
    internal static void Release(WorkroomUiState uiState) { CloseActive(uiState); uiState.AutoFillPointerOwned = false; uiState.AutoFillNeutralFrames = 0; uiState.AutoFillInputFrame = -1; }
}
