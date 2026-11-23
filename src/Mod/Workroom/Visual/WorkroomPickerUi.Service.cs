using System.Linq;
using TMPro;
using UnityEngine;

namespace PCExpansion;

internal sealed partial class WorkroomPickerUi
{
    private GameObject serviceHeader = null!, serviceRegions = null!, serviceConfirm = null!;
    private TextMeshProUGUI serviceHint = null!, serviceCount = null!;
    private bool serviceLayoutInitialized, serviceChoosingRegions;

    internal bool IsServicePopupOpen => service != null && Open;
    internal RectTransform? ServicePopupRect => IsServicePopupOpen ? UiElements.Rect(popup) : null;
    internal RectTransform? ServiceTitleBarRect => IsServicePopupOpen ? UiElements.Rect(serviceHeader) : null;

    private void LayoutService()
    {
        if (!OwnedUiCleanup.IsAlive(serviceHeader))
        {
            serviceHeader = UiElements.Image(popup.transform, "ServiceTitleBar", Color.clear, true).gameObject;
            serviceHint = Label(serviceHeader.transform, "ServiceHint", 72, 2, 190, 24, 9);
            serviceHint.enableWordWrapping = true;
            serviceHint.enableAutoSizing = true; serviceHint.fontSizeMin = 7; serviceHint.fontSizeMax = 9;
            serviceHint.raycastTarget = false;
            serviceRegions = Button(popup.transform, "ServiceRegions", 8, 64, 90, 26, "", ShowServiceRegions, 10);
            serviceConfirm = Button(popup.transform, "ServiceConfirm", 90, 338, 120, 26, "", () => { if (service?.Confirm() != false) CloseActive(uiState); });
            serviceCount = Label(popup.transform, "ServiceCount", 8, 122, 284, 20, 10);
            serviceCount.alignment = TextAlignmentOptions.Center;
        }
        serviceHeader.SetActive(true); serviceHint.gameObject.SetActive(true);
        serviceRegions.SetActive(true); serviceConfirm.SetActive(true); serviceCount.gameObject.SetActive(true);
        layer.transform.Find("Dim").gameObject.SetActive(false);
        foreach (var button in sourceButtons.Concat(popupSources)) button.SetActive(false);
        // The host sets the initial screen position. Refreshes only resize, preserving dragging.
        if (!serviceLayoutInitialized)
        {
            UiElements.Place(popup, 0, 0, 300, 372);
            serviceLayoutInitialized = true;
        }
        else UiElements.Rect(popup).sizeDelta = new Vector2(300, 372);
        UiElements.Place(serviceHeader, 6, 2, 264, 28);
        title.transform.SetParent(serviceHeader.transform, false);
        UiElements.Place(title.gameObject, 2, 2, 68, 24); title.fontSize = 12; title.enableAutoSizing = true; title.fontSizeMin = 8; title.fontSizeMax = 12; title.raycastTarget = false;
        UiElements.Place(popup.transform.Find("ClosePicker").gameObject, 274, 4, 20, 24);
        Set(popup.transform.Find("ClosePicker").gameObject, "×");
        serviceHint.text = LanguageText.Get("production.service.picker_hint");
        Set(serviceConfirm, service?.Melting == true ? LanguageText.Get("production.cycle.confirm_metal") : LanguageText.Get("production.service.picker_confirm"));
        PaintServiceRegions();
        UiElements.Place(search.gameObject, 8, 34, 204, 24);
        UiElements.Place(search.textViewport.gameObject, 8, 2, 188, 20);
        UiElements.Place(search.textComponent.gameObject, 0, 0, 188, 20);
        UiElements.Place(search.placeholder.gameObject, 0, 0, 188, 20);
        UiElements.Place(clear, 218, 34, 74, 24);
        UiElements.Place(categoryButton, 104, 64, 90, 26);
        UiElements.Place(typeButton, 200, 64, 92, 26);
        UiElements.Place(tierButton, 8, 94, 90, 26);
        UiElements.Place(stateButton, 104, 94, 90, 26);
        UiElements.Place(availableButton, 200, 94, 92, 26);
        foreach (var control in new[] { serviceRegions, categoryButton, typeButton, tierButton, stateButton, availableButton, clear })
        {
            var label = control.GetComponentInChildren<TextMeshProUGUI>();
            label.fontSize = 10; label.enableWordWrapping = true;
        }
        returnButton.SetActive(false); unrepairableButton.SetActive(false);
        UiElements.Place(empty.gameObject, 8, 146, 284, 166);
        UiElements.Place(popup.transform.Find("Previous").gameObject, 8, 338, 42, 26);
        UiElements.Place(popup.transform.Find("Next").gameObject, 250, 338, 42, 26);
        UiElements.Place(footer.gameObject, 8, 319, 284, 16);
        choices.transform.SetParent(popup.transform, false); UiElements.Stretch(choices);
        foreach (var button in popup.GetComponentsInChildren<UnityEngine.UI.Button>(true))
            WorkroomPanelSkin.Style(button.gameObject, WorkroomPanelSkin.SkinStyle.Ghost, explicitRadius: RenderingGeometry.ControlRadius);
        if (ChoicesOpen) LayoutChoices(choiceButtons.Count(button => button.activeSelf));
    }

    private void LayoutServiceRow(Row row, int index)
    {
        UiElements.Place(row.Root, 8, 146 + index * 43, 284, 41);
        UiElements.Place(row.IconBackground, 4, 4, 32, 32);
        UiElements.Place(row.Name.gameObject, 42, 1, 238, 21);
        UiElements.Place(row.Detail.gameObject, 42, 21, 238, 18);
        row.Name.fontSize = 11; row.Detail.fontSize = 9;
    }

    private void PaintServiceCount(int currentPage, int pages, int total)
    {
        footer.text = Text("page", currentPage, pages);
        serviceCount.text = service?.Melting == true ? LanguageText.Get("production.cycle.selected_ingots", service.IngotCount) : Text("available_count", visible.Count(entry => entry.Reason.Length == 0), total);
        if (!candidatesComplete) serviceCount.text += " · " + Text("incomplete_sources");
        UiFonts.Require(serviceHint.text + serviceCount.text + serviceRegions.GetComponentInChildren<TextMeshProUGUI>().text);
    }

    private void PaintServiceRegions()
    {
        if (service?.BoxOnly == true) { Set(serviceRegions, Text("source_box")); return; }
        var count = Enumerable.Range(0, 3).Count(index => (uiState.PickerSources & (PlacementSource)(1 << index)) != 0);
        Set(serviceRegions, count == 3 ? LanguageText.Get("production.service.source_all") :
            count == 0 ? LanguageText.Get("production.service.source_none") :
            count == 1 ? Text(new[] { "source_room", "source_box", "source_shop" }[
                Enumerable.Range(0, 3).First(index => (uiState.PickerSources & (PlacementSource)(1 << index)) != 0)]) :
            LanguageText.Get("production.service.source_selected", count));
        if (serviceChoosingRegions)
            for (var i = 0; i < 3; i++)
                WorkroomPanelSkin.Selected(choiceButtons[i], (uiState.PickerSources & (PlacementSource)(1 << i)) != 0);
    }

    private void ShowServiceRegions()
    {
        if (service?.BoxOnly == true) return;
        if (ChoicesOpen && serviceChoosingRegions) { HideChoices(); return; }
        ShowChoices(new[] { Text("source_room"), Text("source_box"), Text("source_shop") }, -1, _ => { });
        serviceChoosingRegions = true;
        PaintServiceRegions();
    }

    private void ToggleServiceRegion(int index)
    {
        uiState.PickerSources ^= (PlacementSource)(1 << index); uiState.SourceRevision++;
        foreach (var picker in uiState.Pickers) picker.PaintSources();
        page = 0; Rebuild(true); PaintServiceRegions();
    }

    private void LayoutChoices(int count)
    {
        var narrow = service != null;
        choices.transform.SetParent(narrow ? popup.transform : layer.transform, false); UiElements.Stretch(choices);
        UiElements.Place(choices.transform.Find("Options").gameObject, narrow ? 8 : 188, narrow ? 92 : 144,
            narrow ? 284 : 504, 12 + ((count + 2) / 3) * 32);
        for (var i = 0; i < choiceButtons.Count; i++)
        {
            UiElements.Place(choiceButtons[i], (narrow ? 4 : 6) + i % 3 * (narrow ? 94 : 164),
                6 + i / 3 * 32, narrow ? 88 : 160, 28);
            var label = choiceButtons[i].GetComponentInChildren<TextMeshProUGUI>();
            label.fontSize = narrow ? 9.5f : 11; label.enableWordWrapping = narrow;
        }
        if (!narrow) return;
        serviceHeader.transform.SetAsLastSibling(); title.transform.SetAsLastSibling();
        serviceHint.transform.SetAsLastSibling(); serviceRegions.transform.SetAsLastSibling();
        popup.transform.Find("ClosePicker").SetAsLastSibling(); serviceConfirm.transform.SetAsLastSibling();
    }

    private bool AllowsServiceControl(GameObject button) => IsServicePopupOpen &&
        (button.transform.IsChildOf(serviceConfirm.transform) || button.transform.IsChildOf(serviceRegions.transform) ||
         button.transform.IsChildOf(popup.transform.Find("ClosePicker")));

    private void HideServiceControls()
    {
        if (!OwnedUiCleanup.IsAlive(serviceHeader)) return;
        foreach (var control in new[] { serviceHeader, serviceHint.gameObject, serviceRegions, serviceConfirm, serviceCount.gameObject })
            control.SetActive(false);
        serviceLayoutInitialized = false;
        foreach (var button in popup.GetComponentsInChildren<UnityEngine.UI.Button>(true))
            WorkroomPanelSkin.Style(button.gameObject, WorkroomPanelSkin.SkinStyle.Ghost,
                button.name.StartsWith("PickerSource", System.StringComparison.Ordinal) ||
                button.name is "Category" or "Type" or "Tier" or "State" or "Available" or "Unrepairable");
        title.transform.SetParent(popup.transform, false);
        UiElements.Place(title.gameObject, 12, 4, 330, 24); title.fontSize = 13; title.enableAutoSizing = false;
        var close = popup.transform.Find("ClosePicker").gameObject;
        UiElements.Place(close, 470, 4, 46, 24); Set(close, "Esc");
        UiElements.Place(search.gameObject, 12, 34, 372, 28);
        UiElements.Place(search.textViewport.gameObject, 8, 2, 356, 24);
        UiElements.Place(search.textComponent.gameObject, 0, 0, 356, 24);
        UiElements.Place(search.placeholder.gameObject, 0, 0, 356, 24);
        UiElements.Place(clear, 390, 34, 126, 28);
        UiElements.Place(empty.gameObject, 24, 122, 480, 160);
        foreach (var row in rows)
        {
            UiElements.Place(row.IconBackground, 4, 3, 42, 41);
            row.Name.fontSize = 13; row.Detail.fontSize = 10.5f;
        }
        foreach (var button in popupSources) button.SetActive(true);
        choices.transform.SetParent(layer.transform, false); UiElements.Stretch(choices);
    }
}