using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PCExpansion;

internal sealed partial class WorkroomInventoryUi
{
    private GameObject? sortLayer, sortMenu;
    private bool sortInputOwned;
    private int sortInputFrame = -1, sortNeutralFrames;
    private long sortEpoch, sortRevision;
    internal bool SortMenuOpen => OwnedUiCleanup.IsAlive(sortLayer) && sortLayer!.activeSelf;
    internal bool SortInputHeld
    {
        get
        {
            if (SortMenuOpen) return true;
            if (!sortInputOwned || sortInputFrame == Time.frameCount) return sortInputOwned;
            sortInputFrame = Time.frameCount;
            var neutral = !Input.anyKey && Input.compositionString.Length == 0;
            for (var i = 0; i < 7; i++)
                neutral &= !Input.GetMouseButton(i) && !Input.GetMouseButtonDown(i) && !Input.GetMouseButtonUp(i);
            sortNeutralFrames = neutral ? sortNeutralFrames + 1 : 0;
            if (sortNeutralFrames >= 2) sortInputOwned = false;
            return sortInputOwned;
        }
    }
    private void ShowSortMenu(Vector2 point)
    {
        if (!uiState.Ready(owner.Storage.State.Epoch)) return;
        if (!OwnedUiCleanup.IsAlive(sortLayer))
        {
            var menuFont = UiFonts.Require(LanguageText.Get("workroom.inventory.parts_first") +
                LanguageText.Get("workroom.inventory.components_first"));
            sortLayer = UiElements.New("InventorySortingLayer", grid.transform.parent);
            UiElements.Stretch(sortLayer);
            var overlay = sortLayer.AddComponent<Canvas>();
            overlay.overrideSorting = true; overlay.sortingOrder = 32680;
            sortLayer.AddComponent<GraphicRaycaster>();
            var dismiss = UiElements.Button(canvas, sortLayer.transform, "DismissSort", Color.clear, context.Bind(CloseSortMenu));
            UiElements.Place(dismiss, -8192, -8192, 16384, 16384);
            sortMenu = WorkroomPanelSkin.Panel(sortLayer, "InventorySorting", 0, 0, 240, 76, WorkroomPanelSkin.Paper, 6);
            sortMenu.GetComponent<Image>().raycastTarget = true;
            foreach (var componentsFirst in new[] { false, true })
            {
                var mode = componentsFirst;
                var text = mode ? LanguageText.Get("workroom.inventory.components_first") : LanguageText.Get("workroom.inventory.parts_first");
                var button = WorkroomPanelSkin.Button(canvas, sortMenu.transform, mode ? "ComponentsFirst" : "PartsFirst",
                    text, menuFont, 13, () => SortInventory(mode));
                UiElements.Place(button, 6, mode ? 40 : 6, 228, 30);
                WorkroomPanelSkin.Style(button, WorkroomPanelSkin.SkinStyle.Ghost);
                button.GetComponentInChildren<TextMeshProUGUI>().enableWordWrapping = false;
            }
        }
        sortEpoch = owner.Storage.State.Epoch; sortRevision = owner.Storage.State.Revision;
        sortInputOwned = true; sortNeutralFrames = 0; sortInputFrame = Time.frameCount;
        // Keep the choices inside the grid at its lower and right edges.
        UiElements.Place(sortMenu!, GridLeft + Mathf.Clamp(point.x, 0, WorkroomStorageState.Columns * Cell - 240),
            GridTop + Mathf.Clamp(point.y, 0, WorkroomStorageState.Rows * Cell - 76), 240, 76);
        sortLayer!.SetActive(true); sortLayer.transform.SetAsLastSibling();
        ResetClicks(); information.Clear(); uiState.MarkConsumed();
    }
    private bool UpdateSortMenu()
    {
        if (!SortMenuOpen) return SortInputHeld;
        if (sortEpoch != owner.Storage.State.Epoch || sortRevision != owner.Storage.State.Revision)
        {
            CloseSortMenu();
            owner.Storage.NotifyText(PlacementAdapter.Text("changed")); return true;
        }
        if (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1))
        {
            if (Input.GetKeyDown(KeyCode.Escape)) escapeFrame = Time.frameCount;
            CloseSortMenu(); return true;
        }
        information.Clear();
        WorkroomPanelSkin.Update(canvas, true);
        return true;
    }
    private void CloseSortMenu()
    {
        if (!SortMenuOpen) return;
        OwnedUiCleanup.Deactivate(sortLayer);
        sortInputOwned = true; sortNeutralFrames = 0; sortInputFrame = Time.frameCount;
        uiState.MarkConsumed();
    }
    private void SortInventory(bool componentsFirst)
    {
        if (!SortMenuOpen || !context.IsCurrent || !uiState.Ready(sortEpoch)) return;
        var expectedEpoch = sortEpoch; var expectedRevision = sortRevision;
        CloseSortMenu();
        if (owner.Placement.SortRoom(componentsFirst, expectedEpoch, expectedRevision))
        {
            ClearSelection(expectedEpoch); ResetClicks();
            owner.Storage.NotifyText(LanguageText.Get("workroom.inventory.sort_done"));
        }
        else if (owner.Placement.LastOutcome != PlacementOutcome.Stale)
            owner.Storage.NotifyText(LanguageText.Get("workroom.inventory.sort_failed"));
    }
}
