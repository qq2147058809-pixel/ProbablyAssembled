using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PCExpansion;

internal sealed partial class ProductionCycleDashboard
{
    // Fixed pixel surfaces do not measure hidden controls or natural-width native captions.
    private EmptyPixelElement machineSurface = null!;
    private RectTransform? sampleDropRect, ingotDropRect;
    internal RectTransform? SampleDropRect => sampleDropRect;
    internal RectTransform? IngotDropRect => ingotDropRect;
    private Image blueprintIcon = null!;
    private Image samplePicture = null!, progressFill = null!, metalFill = null!;
    private TextMeshProUGUI metalVolume = null!;
    private TMP_InputField quantityInput = null!;
    private MachineryButton blueprintButton = null!, powerButton = null!;
    private GameObject? blueprintPopup;
    private readonly List<MachineryButton> blueprintRows = new();
    private readonly List<(MachineryButton Button, TextMeshProUGUI Caption)> boundedButtons = new();
    private readonly List<(MachineryText Label, int Width, int Height)> boundedLabels = new();
    private int blueprintPage;
    private const int BlueprintPageSize = 4;
    private const int ManufacturingWidth = 250, MetalBayWidth = 78, ConfigLeft = 81;
    private const int GaugeHeight = 54, GaugeWidth = 6, ActionHeight = 15;
    private const int QueueHeight = 4 + ProductionRuntime.QueueCapacity * 16;
    private const int BayTop = QueueHeight + 3, BayHeight = 82;
    private const int DetailsTop = BayTop + BayHeight + 3, DetailsHeight = 54;
    private const int PowerTop = DetailsTop + DetailsHeight + 3;

    private MachineryPanel BuildMachineLayout()
    {
        var grid = UISettings.current.gridSize;
        var width = Scanner ? Math.Max(112, grid * 3 + 12) : ManufacturingWidth;
        machineSurface = new EmptyPixelElement(width, Scanner ? grid * 3 + 174 : PowerTop + ActionHeight + 2);
        machineSurface.handler.image.raycastTarget = false;
        if (Scanner)
        {
            var well = LayoutImage(machineSurface.handler.transform, "ResearchSampleWell", (width - grid * 3) / 2, 4, grid * 3, grid * 3, WorkroomPanelSkin.Field, true);
            sampleDropRect = well.rectTransform;
            UiSurfaceAssets.Fill(well, RenderingGeometry.ControlRadius);
            // The well itself is a hit target; its grid and scaled sprite do not intercept drops.
            for (var i = 1; i < 3; i++)
            {
                LayoutImage(well.transform, "GridColumn", i * grid, 0, 1, grid * 3, ProductionMachineSkin.ModuleLine, false);
                LayoutImage(well.transform, "GridRow", 0, i * grid, grid * 3, 1, ProductionMachineSkin.ModuleLine, false);
            }
            samplePicture = LayoutImage(well.transform, "Sample", 3, 3, grid * 3 - 6, grid * 3 - 6, Color.white, false);
            samplePicture.preserveAspect = true;
            var y = grid * 3 + 8;
            PlaceLayout(selection, 6, y, width - 12, 20);
            var track = LayoutImage(machineSurface.handler.transform, "ResearchProgress", 6, y + 37, width - 12, 7, WorkroomPanelSkin.Field, false);
            UiSurfaceAssets.Fill(track, 3);
            progressFill = LayoutImage(track.transform, "Progress", 0, 0, 0, 7, WorkroomPanelSkin.Teal, false);
            UiSurfaceAssets.Fill(progressFill, 3);
            PlaceLayout(preview, 6, y + 48, width - 12, 25);
            PlaceLayout(status, 6, y + 22, width - 12, 13);
            PlaceLayout(stats, 6, y + 74, width - 12, 26);
            var actions = new[] { choose, primary, cancelScan };
            const int actionWidth = 90;
            for (var i = 0; i < actions.Length; i++)
                PlaceLayout(actions[i], (width - actionWidth) / 2, y + 103 + i * 19, actionWidth, ActionHeight);
        }
        else BuildManufacturingControls();
        return MachineHelper.Panel(Scanner ? LanguageText.Get("production.cycle.research") : LanguageText.Get("production.cycle.production"), machineSurface, "control", false);
    }

    // Reserve every batch row on first open so throughput changes never move controls.
    private void BuildManufacturingControls()
    {
        var root = machineSurface.handler.transform;
        // Start at the native panel's content origin, level with both inventory intakes.
        var queueWell = LayoutImage(root, "ManufacturingQueueWell", 0, 0, ManufacturingWidth, QueueHeight, WorkroomPanelSkin.Field, false);
        new ProductionMachineSkin.Rim(queueWell.transform, "QueueInset").Paint(WorkroomPanelSkin.Field, true);
        for (var i = 0; i < queue.Length; i++)
        {
            var y = 3 + i * 16;
            queue[i] = (LayoutText(queueWell.transform, "Batch" + i, 4, y, 92, 14, 7),
                LayoutText(queueWell.transform, "Progress" + i, 97, y, 30, 14, 7),
                LayoutText(queueWell.transform, "Yield" + i, 128, y, 42, 14, 7));
            FitCentered(queue[i].Name);
            FitCentered(queue[i].Progress);
            FitCentered(queue[i].Yield);
            PlaceLayout(decrease[i], ManufacturingWidth - 77, y, 19, 14, queueWell.transform);
            PlaceLayout(increase[i], ManufacturingWidth - 56, y, 19, 14, queueWell.transform);
            PlaceLayout(cancel[i], ManufacturingWidth - 23, y, 19, 14, queueWell.transform);
        }

        var machineBays = UiElements.Rect(UiElements.New("MachineBays", root));
        UiElements.Place(machineBays.gameObject, 0, BayTop, ManufacturingWidth, BayHeight);
        var bayColor = Color.Lerp(WorkroomPanelSkin.Paper, WorkroomPanelSkin.Field, .55f);
        if (HasMetalBay) BuildMetalBay(machineBays, bayColor);

        const int configWidth = ManufacturingWidth - ConfigLeft;
        var configPlate = LayoutImage(machineBays, "RecipeSetup", HasMetalBay ? ConfigLeft : (ManufacturingWidth - configWidth) / 2, 0, configWidth, BayHeight, bayColor, false);
        UiSurfaceAssets.Fill(configPlate, RenderingGeometry.ControlRadius);
        var config = configPlate.transform;
        var heading = LayoutText(config, "ConfigTitle", 4, 1, configWidth - 8, 13, 7);
        heading.text = LanguageText.Get("serverroom.web.configured");
        FitCentered(heading);
        var center = configWidth / 2;
        blueprintButton = new ProductionMachineButton(LanguageText.Get("production.cycle.blueprint_list"), ToggleBlueprints);
        PlaceLayout(previousRecipe, center - 50, 16, 16, ActionHeight, config);
        PlaceLayout(blueprintButton, center - 31, 16, 62, ActionHeight, config);
        PlaceLayout(nextRecipe, center + 34, 16, 16, ActionHeight, config);
        var iconWell = LayoutImage(config, "BlueprintIconWell", 6, 36, 22, 22, WorkroomPanelSkin.Paper, false);
        UiSurfaceAssets.Fill(iconWell, RenderingGeometry.ControlRadius);
        blueprintIcon = UiElements.Image(iconWell.transform, "BlueprintIcon", Color.white, false);
        blueprintIcon.preserveAspect = true;
        var iconRect = blueprintIcon.rectTransform;
        iconRect.anchorMin = iconRect.anchorMax = iconRect.pivot = new Vector2(.5f, .5f);
        iconRect.anchoredPosition = Vector2.zero;
        iconRect.sizeDelta = new Vector2(18, 18);
        PlaceLayout(selection, 32, 36, configWidth - 37, 22, config);
        var quantityRow = UiElements.New("QuantityRow", config);
        var quantityLeft = (configWidth - 102) / 2;
        PlaceLayout(less, quantityLeft, 0, 15, ActionHeight, quantityRow.transform);
        CreateQuantityInput(quantityRow.transform, quantityLeft + 17, 0, 28, ActionHeight);
        PlaceLayout(more, quantityLeft + 47, 0, 15, ActionHeight, quantityRow.transform);
        PlaceLayout(primary, quantityLeft + 65, 0, 37, ActionHeight, quantityRow.transform);
        // Anchor the quantity editor to the bottom of the configuration bay.
        var quantityRect = UiElements.Rect(quantityRow);
        quantityRect.anchorMin = quantityRect.anchorMax = quantityRect.pivot = Vector2.zero;
        quantityRect.anchoredPosition = new Vector2(0, 3);
        quantityRect.sizeDelta = new Vector2(configWidth, ActionHeight);

        var details = LayoutImage(root, "ProcessingDetails", 0, DetailsTop, ManufacturingWidth, DetailsHeight, bayColor, false);
        UiSurfaceAssets.Fill(details, RenderingGeometry.ControlRadius);
        PlaceLayout(preview, 5, 3, ManufacturingWidth - 10, 35, details.transform);
        PlaceLayout(stats, 5, 39, ManufacturingWidth - 10, 14, details.transform);
        powerButton = new ProductionMachineButton("", TogglePower);
        PlaceLayout(powerButton, (ManufacturingWidth - 52) / 2, PowerTop, 52, ActionHeight);
    }

    private void BuildMetalBay(Transform parent, Color bayColor)
    {
        var bay = LayoutImage(parent, "MeltingBay", 0, 0, MetalBayWidth, BayHeight, bayColor, false);
        UiSurfaceAssets.Fill(bay, RenderingGeometry.ControlRadius);
        var title = LayoutText(bay.transform, "MetalBayName", 3, 1, MetalBayWidth - 6, 14, 7);
        title.text = LanguageText.Get("production.cycle.metal_bay");
        FitCentered(title);

        var sprite = RenderHandler.LoadFromAtlas("Items/items_material", "metal_ingot");
        var grid = UISettings.current.gridSize;
        var size = sprite.rect.size;
        var slotWidth = Math.Max(1, (int)size.x / grid) * grid;
        var slotHeight = Math.Max(1, (int)size.y / grid) * grid;
        var well = LayoutImage(bay.transform, "IngotWell", (MetalBayWidth - 13 - slotWidth) / 2,
            16 + (39 - slotHeight) / 2, slotWidth, slotHeight, WorkroomPanelSkin.Field, true);
        UiSurfaceAssets.Fill(well, RenderingGeometry.ControlRadius);
        ingotDropRect = well.rectTransform;
        var ingot = LayoutImage(well.transform, "Ingot", (slotWidth - size.x) / 2f, (slotHeight - size.y) / 2f,
            size.x, size.y, new Color(.65f, .73f, .66f, .32f), false);
        ingot.sprite = sprite;
        new ProductionMachineSkin.Rim(well.transform, "SlotInset").Paint(WorkroomPanelSkin.Field, true);
        var track = LayoutImage(bay.transform, "MetalCapacity", MetalBayWidth - 11, 15, GaugeWidth, GaugeHeight, WorkroomPanelSkin.Field, false);
        UiSurfaceAssets.Fill(track, 2);
        metalFill = LayoutImage(track.transform, "Metal", 0, GaugeHeight, GaugeWidth, 0, new Color32(242, 98, 55, 255), false);
        UiSurfaceAssets.Fill(metalFill, 2);
        new ProductionMachineSkin.Rim(track.transform, "GaugeInset").Paint(WorkroomPanelSkin.Field, true);
        metalVolume = LayoutText(bay.transform, "MetalVolume", 2, 52, MetalBayWidth - 15, 12, 7);
        FitCentered(metalVolume);
        PlaceLayout(metal, 10, BayHeight - ActionHeight - 2, MetalBayWidth - 20, ActionHeight, bay.transform);
    }

    private static void FitCentered(TextMeshProUGUI text)
    {
        text.alignment = TextAlignmentOptions.Center;
        text.enableAutoSizing = true;
        text.fontSizeMin = 5.5f;
        text.fontSizeMax = 7;
    }

    private static Image LayoutImage(Transform parent, string name, float x, float y, float width, float height, Color color, bool raycast)
    {
        var image = UiElements.Image(parent, name, color, raycast);
        UiElements.Place(image.gameObject, x, y, width, height);
        return image;
    }
    private TextMeshProUGUI LayoutText(Transform parent, string name, int x, int y, int width, int height, float size)
    {
        var font = selection.handler.GetComponentInChildren<TextMeshProUGUI>(true).font;
        var text = UiElements.Text(parent, name, "", font, size, true);
        UiElements.Place(text.gameObject, x, y, width, height);
        text.enableWordWrapping = true;
        text.overflowMode = TextOverflowModes.Overflow;
        text.color = WorkroomPanelSkin.Ink;
        return text;
    }
    private void PlaceLayout(PixelElement element, int x, int y, int width, int height, Transform? parent = null)
    {
        element.handler.SetParent(machineSurface.handler);
        if (parent != null) element.handler.transform.SetParent(parent, false);
        if (element is MachineryButton button)
        {
            button.SetSize(width, height).SetFillWidth(false);
            var original = button.handler.GetComponentInChildren<TextMeshProUGUI>(true);
            original.enabled = false;
            var caption = LayoutText(button.handler.transform, "BoundedCaption", 3, 1, width - 6, height - 2, 7);
            FitCentered(caption);
            caption.text = button.text;
            boundedButtons.Add((button, caption));
        }
        else if (element is MachineryText label) boundedLabels.Add((label, width, height));
        element.ResizePixels(width, height);
        UiElements.Place(element.handler.gameObject, x, y, width, height);
    }
    private void CreateQuantityInput(Transform parent, int x, int y, int width, int height)
    {
        var background = LayoutImage(parent, "QuantityInput", x, y, width, height, WorkroomPanelSkin.Field, true);
        UiSurfaceAssets.Fill(background, RenderingGeometry.ControlRadius);
        var text = LayoutText(background.transform, "Value", 3, 1, width - 6, height - 2, 8);
        text.alignment = TextAlignmentOptions.Center;
        quantityInput = UiElements.Add<TMP_InputField>(background.gameObject);
        quantityInput.textViewport = background.rectTransform;
        quantityInput.textComponent = text;
        quantityInput.contentType = TMP_InputField.ContentType.IntegerNumber;
        quantityInput.characterLimit = 3;
        quantityInput.onEndEdit.AddListener(value =>
        {
            if (!Current) return;
            var recipes = runtime!.Recipes;
            if (recipes.Count == 0) return;
            if (int.TryParse(value, out var parsed)) quantity = Math.Max(1, Math.Min(recipes[recipeIndex].BatchLimit, parsed));
            Refresh();
        });
    }

    private void RefreshMachineLayout(ProductionRuntime.View view)
    {
        if (Scanner)
        {
            var sample = view.Sample ?? driver!.Storage.State.Find(selectedSample)?.Item;
            samplePicture.sprite = sample == null ? null : WorkroomInventoryUi.Icon(sample);
            samplePicture.enabled = samplePicture.sprite != null;
            var well = sampleDropRect!;
            var bounds = well.sizeDelta - new Vector2(6, 6);
            WorkroomItemSprite.Pose(samplePicture, 0, false, bounds);
            var fraction = view.Required > 0 ? Mathf.Clamp01((float)view.Progress / view.Required) : 0;
            UiElements.Place(progressFill.gameObject, 0, 0, (machineSurface.widthPixels - 12) * fraction, 7);
        }
        else
        {
            if (HasMetalBay)
            {
                var fraction = view.MetalCapacity > 0 ? Mathf.Clamp01((float)((double)view.StoredMetal / view.MetalCapacity)) : 0;
                UiElements.Place(metalFill.gameObject, 0, GaugeHeight * (1 - fraction), GaugeWidth, GaugeHeight * fraction);
                metalFill.enabled = fraction > 0;
                metalVolume.text = LanguageText.Get("production.cycle.metal_volume", view.StoredMetal, view.MetalCapacity);
            }
            if (!quantityInput.isFocused) quantityInput.SetTextWithoutNotify(quantity.ToString());
            powerButton.SetText(view.PowerOn ? LanguageText.Get("production.cycle.power_on") : LanguageText.Get("production.cycle.power_off"));
        }
        RefreshBoundedButtons();
        foreach (var entry in boundedLabels)
        {
            var text = entry.Label.handler.GetComponentInChildren<TextMeshProUGUI>(true);
            UiElements.Place(text.gameObject, 0, 0, entry.Width, entry.Height);
            var singleLineStats = !Scanner && entry.Label == stats;
            text.enableWordWrapping = !singleLineStats;
            text.enableAutoSizing = true;
            text.fontSizeMin = singleLineStats ? 4.5f : 5.5f;
            text.fontSizeMax = 7;
            text.overflowMode = TextOverflowModes.Overflow;
        }
    }



    private void RefreshBoundedButtons()
    {
        foreach (var entry in boundedButtons)
        {
            // Native Show re-enables its natural-width caption; retain only our bounded copy.
            entry.Button.handler.GetComponentInChildren<TextMeshProUGUI>(true).enabled = false;
            entry.Caption.enabled = !entry.Button.isHidden;
            entry.Caption.text = entry.Button.text;
            entry.Caption.color = entry.Button.isDisabled
                ? Color.Lerp(WorkroomPanelSkin.Ink, WorkroomPanelSkin.Field, .55f) : WorkroomPanelSkin.Ink;
        }
    }

    private void ToggleBlueprints()
    {
        if (!Current) return;
        if (blueprintPopup == null) CreateBlueprints();
        var open = !blueprintPopup!.activeSelf;
        blueprintPopup.SetActive(open);
        if (open) { blueprintPage = recipeIndex / BlueprintPageSize; RefreshBlueprints(); }
    }
    private void CreateBlueprints()
    {
        // Lazy, and parented to the native machine tree: no detached canvas survives closure.
        var background = LayoutImage(machineSurface.handler.transform, "BlueprintChoices", (ManufacturingWidth - 196) / 2, 2, 196, 138, WorkroomPanelSkin.Paper, true);
        UiSurfaceAssets.Fill(background, RenderingGeometry.ControlRadius);
        blueprintPopup = background.gameObject;
        for (var i = 0; i < BlueprintPageSize; i++)
        {
            var row = i;
            var button = new ProductionMachineButton("", () =>
            {
                if (!Current) return;
                var index = blueprintPage * BlueprintPageSize + row;
                if (index >= runtime!.Recipes.Count) return;
                recipeIndex = index; quantity = 1;
                blueprintPopup!.SetActive(false); Refresh();
            });
            PlaceLayout(button, 4, 4 + i * 29, 188, 27, background.transform);
            blueprintRows.Add(button);
        }
        var previous = new ProductionMachineButton("←", () => { blueprintPage--; RefreshBlueprints(); }, 45, 20);
        PlaceLayout(previous, 4, 121, 37, 14, background.transform);
        var close = new ProductionMachineButton("×", () => blueprintPopup!.SetActive(false), 45, 20);
        PlaceLayout(close, 80, 121, 37, 14, background.transform);
        var next = new ProductionMachineButton("→", () => { blueprintPage++; RefreshBlueprints(); }, 45, 20);
        PlaceLayout(next, 155, 121, 37, 14, background.transform);
        blueprintPopup.SetActive(false);
    }
    private bool BlueprintsOpen => blueprintPopup != null && blueprintPopup.activeSelf;

    private void RefreshBlueprints() => ShowBlueprintPage(runtime!.Recipes, MachineryHelper.GetCurrentQualityBonus(machine));

    private void ShowBlueprintPage(IReadOnlyList<ProductionRecipe> recipes, int quality)
    {
        var pages = Math.Max(1, (recipes.Count + BlueprintPageSize - 1) / BlueprintPageSize);
        blueprintPage = (blueprintPage % pages + pages) % pages;
        PaintBlueprintLabels(BlueprintLabels(runtime!, recipes, blueprintPage, quality));
    }

    private void PaintBlueprintLabels(string[] labels)
    {
        for (var i = 0; i < blueprintRows.Count; i++)
        {
            var button = blueprintRows[i];
            if (i >= labels.Length) { button.Hide(); continue; }
            button.Show();
            button.SetText(labels[i]);
        }
        RefreshBoundedButtons();
    }

    private static string[] BlueprintLabels(ProductionRuntime runtime, IReadOnlyList<ProductionRecipe> recipes, int page, int quality)
    {
        var start = page * BlueprintPageSize;
        var labels = new string[Math.Min(BlueprintPageSize, recipes.Count - start)];
        IReadOnlyDictionary<string, int>? available = null;
        for (var i = 0; i < labels.Length; i++)
        {
            var recipe = recipes[start + i];
            var label = LanguageText.Get("production.cycle.blueprint_row", OutputName(recipe.OutputId), recipe.WorkPoints,
                ProductionProgress.Yield(recipe.BaseYieldPercent, quality), quality);
            if (ComponentCatalog.AmdEnabled && recipe.IsCpu)
            {
                var die = recipe.Materials.Keys.Single(id => ProductionCatalog.CpuForDie(id) != null);
                available ??= runtime.AvailableMaterials();
                if (available[die] == 0) label += " · " + LanguageText.Get("production.supply.missing_die");
            }
            labels[i] = label;
        }
        return labels;
    }
}