using System;
using System.Collections.Generic;
using System.Linq;
using PCExpansion.Presentation.Workroom;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PCExpansion;

// Filter state is independent of selection: changing a filter never removes
// items from the batch or confirms a recycling transaction.
internal sealed class RecyclingFilter
{
    internal int Category, Type, Tier, Condition = 2;
    internal bool Unrepairable = true, AvailableOnly = true;
    internal void Reset()
    { Category = Type = Tier = 0; Condition = 2; Unrepairable = true; AvailableOnly = true; }

    internal static bool MatchesRepairability(WorkroomItemCodec.Snapshot item, bool unrepairable) =>
        unrepairable ? ItemSnapshotFacts.PermanentlyUnrepairable(item) : ItemSnapshotFacts.Repairable(item);

    internal bool Matches(WorkroomItemCodec.Snapshot item, string query, string details)
    {
        if (Category > 0 && WorkroomStorageCatalog.CategoryFor(item.Identifier) != WorkroomQueryPresentation.Categories[Category]) return false;
        if (Type > 0 && WorkroomStorageCatalog.TypeFor(item) != new[] { "all", "dismantled", "component" }[Type]) return false;
        if (Tier > 0 && (item.Nodes.Count > 0 ? WorkroomComponentAssembly.Configuration(item) : ComponentCatalog.Find(item.Identifier)?.Tier ?? 0) != Tier) return false;
        var intact = WorkroomComponentAssembly.Intact(item);
        if (Condition == 1 && !intact || Condition == 2 && intact) return false;
        if (!BatchRecyclingAdapter.Eligible(item) || !MatchesRepairability(item, Unrepairable)) return false;
        return query.Length == 0 || item.DisplayName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
            item.Identifier.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 || details.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}

internal sealed partial class WorkroomRecyclingUi
{
    private readonly RecyclingFilter filter = new();
    private GameObject filters = null!, categoryButton = null!, typeButton = null!, tierButton = null!,
        conditionButton = null!, repairButton = null!, availableButton = null!;
    private readonly List<GameObject> sourceButtons = new();
    private TMP_InputField search = null!;
    private List<PlacementCandidate> candidates = new();
    private bool filtersOpen, candidatesComplete;
    private long candidateGeneration = -1;
    private int seenSources = -1;
    private string query = "", pendingQuery = "";
    private float queryAt;

    private void MakeFilters()
    {
        filters = WorkroomPanelSkin.Panel(body, "RecyclingFilters", 12, 34, 504, 120, WorkroomPanelSkin.Field, 6);
        categoryButton = FilterButton("Category", 0, 30, 190, () =>
        { filter.Category = (filter.Category + 1) % WorkroomQueryPresentation.Categories.Length; ApplyFilter(); });
        typeButton = FilterButton("Type", 196, 30, 156, () => { filter.Type = (filter.Type + 1) % 3; ApplyFilter(); });
        tierButton = FilterButton("Tier", 358, 30, 146, () => { filter.Tier = (filter.Tier + 1) % 6; ApplyFilter(); });
        conditionButton = FilterButton("Condition", 0, 60, 132, () =>
        { filter.Condition = (filter.Condition + 1) % 3; if (filter.Condition == 1) filter.Unrepairable = false; ApplyFilter(); });
        repairButton = FilterButton("Repairability", 138, 60, 172, () =>
        { filter.Unrepairable = !filter.Unrepairable; if (filter.Unrepairable) filter.Condition = 2; ApplyFilter(); });
        availableButton = FilterButton("Availability", 316, 60, 188, () => { filter.AvailableOnly = !filter.AvailableOnly; ApplyFilter(); });
        for (var i = 0; i < 3; i++)
        {
            var origin = (PlacementSource)(1 << i);
            sourceButtons.Add(FilterButton("Source" + i, i * 118, 90, 112, () =>
            { uiState.PickerSources ^= origin; uiState.SourceRevision++; CaptureCandidates(); ApplyFilter(); }));
        }
        var reset = Button(filters.transform, "ResetFilters", 354, 90, 150, WorkroomPickerUi.Text("clear"), () =>
        {
            filter.Reset(); query = pendingQuery = ""; search.SetTextWithoutNotify("");
            uiState.PickerSources = PlacementSource.All; uiState.SourceRevision++;
            CaptureCandidates(); ApplyFilter();
        });
        WorkroomPanelSkin.Style(reset, WorkroomPanelSkin.SkinStyle.Ghost);
        var background = UiElements.Image(filters.transform, "RecyclingSearch", WorkroomPanelSkin.Field, true);
        UiElements.Place(background.gameObject, 0, 0, 504, 26);
        UiSurfaceAssets.Outline(background, 6);
        var viewport = UiElements.New("TextViewport", background.transform); UiElements.Place(viewport, 8, 1, 488, 24);
        viewport.AddComponent<RectMask2D>();
        var text = UiElements.Text(viewport.transform, "Text", "", font, 12, true);
        var placeholder = UiElements.Text(viewport.transform, "Placeholder", WorkroomPickerUi.Text("search"), font, 12, true);
        foreach (var label in new[] { text, placeholder })
        { UiElements.Place(label.gameObject, 0, 0, 488, 24); label.richText = false; label.enableWordWrapping = false; }
        WorkroomPanelSkin.Label(placeholder, 12, .35f);
        search = background.gameObject.AddComponent<TMP_InputField>(); search.targetGraphic = background;
        search.textViewport = UiElements.Rect(viewport); search.textComponent = text; search.placeholder = placeholder; search.fontAsset = font;
        search.pointSize = 12; search.lineType = TMP_InputField.LineType.SingleLine; search.contentType = TMP_InputField.ContentType.Standard;
        search.characterLimit = 120; search.richText = false; search.restoreOriginalTextOnEscape = false;
        search.navigation = new Navigation { mode = Navigation.Mode.None }; search.transition = Selectable.Transition.None;
        filters.SetActive(false);
    }
    private GameObject FilterButton(string name, float x, float y, float width, Action action) =>
        Button(filters.transform, name, x, y, width, "", () => { BlurSearch(); action(); });
    private void PaintFilters()
    {
        void Paint(GameObject button, string label, bool active)
        { button.GetComponentInChildren<TextMeshProUGUI>().text = label; WorkroomPanelSkin.Selected(button, active); }
        Paint(categoryButton, WorkroomStorage.Text("category." + WorkroomQueryPresentation.Categories[filter.Category]), filter.Category > 0);
        Paint(typeButton, WorkroomStorage.Text("type." + new[] { "all", "dismantled", "component" }[filter.Type]), filter.Type > 0);
        Paint(tierButton, filter.Tier == 0 ? WorkroomPickerUi.Text("tier_all") : WorkroomPickerUi.Text("tier", filter.Tier), filter.Tier > 0);
        Paint(conditionButton, WorkroomPickerUi.Text(new[] { "state_all", "state_intact", "state_broken" }[filter.Condition]), filter.Condition > 0);
        Paint(repairButton, WorkroomPickerUi.Text(filter.Unrepairable ? "unrepairable" : "repair_all"), true);
        Paint(availableButton, WorkroomPickerUi.Text(filter.AvailableOnly ? "only_available" : "show_all"), filter.AvailableOnly);
        for (var i = 0; i < sourceButtons.Count; i++)
            Paint(sourceButtons[i], WorkroomPickerUi.Text(new[] { "source_room", "source_box", "source_shop" }[i]), (uiState.PickerSources & (PlacementSource)(1 << i)) != 0);
    }
    private void CaptureCandidates()
    {
        var result = owner.Placement.Candidates(uiState.PickerSources);
        candidates = result.Items.ToList(); candidatesComplete = result.Complete;
        candidateGeneration = owner.Placement.Generation; seenSources = uiState.SourceRevision;
    }
    private IEnumerable<PlacementCandidate> FilteredCandidates() => candidates.Where(c =>
        filter.Matches(c.Item, query, query.Length == 0 ? "" : WorkroomPickerUi.Details(c)) &&
        (!filter.AvailableOnly || owner.Placement.Reason(WorkroomComponentAssembly.Disassembly, c).Length == 0));
    private static Group[] AvailableGroups(IEnumerable<PlacementCandidate> filtered)
    {
        var result = new List<Group>();
        var buckets = new Dictionary<(PlacementSource, string, long, string, bool), List<Group>>();
        foreach (var candidate in filtered)
        {
            var item = candidate.Item;
            var key = (candidate.Origin, candidate.Inventory, item.Value, item.DisplayName, item.Broken);
            if (!buckets.TryGetValue(key, out var matches)) buckets.Add(key, matches = new List<Group>());
            var group = matches.FirstOrDefault(g => ItemSnapshotFacts.SameRecyclingSpec(g.Candidates[0].Item, item));
            if (group == null) { group = new Group(); matches.Add(group); result.Add(group); }
            group.Candidates.Add(candidate);
        }
        return result.ToArray();
    }
    private void ApplyFilter()
    {
        if (Input.compositionString.Length == 0) query = pendingQuery = (search.text ?? "").Trim();
        page = 0; RenderRows();
    }
    private void AddCandidate(Group group)
    {
        var candidate = group.Candidates.FirstOrDefault(c => !selected.Contains(c.Id) &&
            owner.Placement.Reason(WorkroomComponentAssembly.Disassembly, c).Length == 0);
        if (candidate == null) return;
        if (candidate.Origin != PlacementSource.Shop) Add(new[] { candidate.Id }, epoch);
        else Collect(new[] { candidate });
    }
    private void AddFiltered()
    {
        FinishNumber(); BlurSearch(); CaptureCandidates(); ApplyFilter();
        if (!candidatesComplete) { owner.Placement.Storage.NotifyText(WorkroomPickerUi.Text("incomplete_sources")); return; }
        var matching = FilteredCandidates().Where(c => !selected.Contains(c.Id) &&
            BatchRecyclingAdapter.Eligible(c.Item) &&
            owner.Placement.Reason(WorkroomComponentAssembly.Disassembly, c).Length == 0).ToArray();
        if (matching.Length == 0) { owner.Placement.Storage.NotifyText(WorkroomPickerUi.Text("bulk_none")); return; }
        Collect(matching);
    }
    private void Collect(IReadOnlyList<PlacementCandidate> matching)
    {
        var ids = owner.Placement.CollectRecycling(matching, epoch, out var complete);
        var added = ids.Count == 0 ? 0 : AddBatch(ids, epoch);
        Refresh();
        owner.Placement.Storage.NotifyText(WorkroomPickerUi.Text(added < 0 ? "bulk_failed" : complete ? "bulk_added" : "bulk_partial", added));
    }
    private void BlurSearch()
    {
        search.DeactivateInputField();
        var events = EventSystem.current;
        if (UiElements.Alive(events) && events.currentSelectedGameObject != null && events.currentSelectedGameObject.ReferenceKey() == search.gameObject.ReferenceKey())
            events.SetSelectedGameObject(null);
    }
    private void UpdateSearch(bool allowed)
    {
        if (!Open) return;
        search.interactable = allowed && filtersOpen;
        if (search.isFocused) { keyboardOwned = true; neutralFrames = 0; }
        if (Input.GetMouseButtonDown(0) && !RectTransformUtility.RectangleContainsScreenPoint(UiElements.Rect(search.gameObject), Input.mousePosition, null)) BlurSearch();
        if (!filtersOpen || Input.compositionString.Length != 0) return;
        var value = (search.text ?? "").Trim();
        if (value != pendingQuery) { pendingQuery = value; queryAt = Time.realtimeSinceStartup + .15f; }
        if (pendingQuery != query && (Time.realtimeSinceStartup >= queryAt || allowed && search.isFocused &&
            (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)))) ApplyFilter();
    }
}
