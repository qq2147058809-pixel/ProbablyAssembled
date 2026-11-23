using System;
using PCExpansion.Presentation.Workroom;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using PCExpansion.Logic.Workroom;
using UnityEngine;
using UnityEngine.UI;

namespace PCExpansion;

/// <summary>A selection preview: input records stay at their original locations until the batch commits.</summary>
internal sealed partial class WorkroomRecyclingUi
{
    private sealed class Group
    {
        internal readonly List<WorkroomStorageState.Record> Records = new();
        internal readonly List<PlacementCandidate> Candidates = new();
        internal WorkroomStorageState.Record First => Records[0];
    }
    private sealed class Row
    {
        internal GameObject Root = null!, Minus = null!, Number = null!, Plus = null!, Remove = null!;
        internal Image Icon = null!;
        internal TextMeshProUGUI Label = null!;
        internal Group? Group;
    }
    private readonly WorkroomAssemblyWindow owner;
    private readonly WorkroomUiState uiState;
    private readonly GameObject root, body;
    private readonly Canvas canvas;
    private readonly TMP_FontAsset font;
    private readonly List<Group> groups = new();
    private readonly HashSet<string> selected = new(StringComparer.Ordinal);
    private readonly Row[] rows = new Row[3];
    private readonly GameObject[] materialButtons = new GameObject[5], tabs = new GameObject[2];
    private readonly TextMeshProUGUI pageLabel, summary;
    private readonly GameObject clear, bulk, previous, next, ghostRoot;
    private readonly Image ghost;
    private readonly RoomAudioRuntime audio;
    private readonly BatchRecyclingRuntime runtime;
    private BatchRecyclingRuntime.View? plan;
    private long epoch = -1, revision = -1;
    private int page, chosenPage, materialIndex, lastCommitFrame = -1;
    private string locale = "";
    private bool busy, keyboardOwned, replaceNumber, selectedTab;
    private string? stagedId;
    private int neutralFrames, inputFrame = -1, readFrame = -1;
    private Group? editing;
    private string numberText = "";
    private static readonly string[] Keys = { "title", "available", "selected", "source_all", "source_room", "source_box", "source_slot",
        "source_line", "selected_line", "material", "summary", "empty", "page", "clear", "execute", "full", "changed", "unavailable",
        "hint", "pick_failed", "invalid_material", "invalid_source", "zero", "ready", "done" };
    internal static string FontText => string.Join("", Keys.Select(k => Text(k, 0, 0, 0, 0, 0, 0, 0, 0))) +
        string.Join("", Recycling.MaterialIds.Select(MaterialName)) + LanguageText.Get("workroom.recycle.filters") + "0123456789+-×↑↓";
    private static string Text(string key, params object[] values) => BatchRecyclingAdapter.Label(key, values);
    private static string MaterialName(string id) => LanguageText.Get("material." + id);
    internal bool Open => owner.Open && OwnedUiCleanup.IsAlive(root) && root.activeSelf;
    internal bool Dragging => Open && owner.Dragging;
    internal bool Alive => OwnedUiCleanup.IsAlive(owner.Root) && OwnedUiCleanup.IsAlive(root);
    internal bool CanCommit => Current && editing == null && plan?.Allowed == true && !busy;
    internal bool OwnsTextInput { get { SampleInput(); return keyboardOwned || Open && filtersOpen && search.isFocused; } }
    internal int SiblingIndex(Vector2 point) => Hit(point) ? owner.Root.transform.GetSiblingIndex() : -1;
    internal bool Hit(Vector2 point) => Open && owner.Hit(point) &&
        RectTransformUtility.ScreenPointToLocalPointInRectangle(UiElements.Rect(owner.Root), point, null, out var p) &&
        p.y <= -114 && p.y >= -386 && p.x >= 176 && p.x <= 704;
    internal bool HitDrop(Vector2 point) => Hit(point) &&
        RectTransformUtility.ScreenPointToLocalPointInRectangle(UiElements.Rect(owner.Root), point, null, out var p) &&
        p.y <= -148 && p.y >= -270 && p.x >= 188 && p.x <= 692;

    internal WorkroomRecyclingUi(BatchRecyclingRuntime runtime, Canvas canvas, WorkroomAssemblyWindow owner, TMP_FontAsset font)
    {
        uiState = owner.UiState;
        audio = canvas.GetComponent<WorkroomUiOwner>().Context.Owner.RoomAudio;
        this.runtime = runtime; this.canvas = canvas; this.font = font; this.owner = owner;
        root = UiElements.New("MixedRecycling", owner.Root.transform);
        UiElements.Stretch(root);
        body = WorkroomPanelSkin.Surface(root, "RecyclingBody", 176, 114, 528, 272);
        for (var i = 0; i < tabs.Length; i++)
        {
            var index = i;
            tabs[i] = Button(body.transform, "ListTab" + i, 12 + i * 130, 4, 124,
                Text(i == 0 ? "available" : "selected"), () =>
                {
                    FinishNumber(); BlurSearch();
                    if (index == 0) { selectedTab = false; filtersOpen = !filtersOpen; }
                    else { selectedTab = true; filtersOpen = false; }
                    RenderRows();
                });
            WorkroomPanelSkin.Style(tabs[i], WorkroomPanelSkin.SkinStyle.Ghost, true);
        }
        clear = Button(body.transform, "ClearBatch", 272, 4, 116, Text("clear"), () => { Clear(); Requote(true); });
        bulk = Button(body.transform, "BulkRecycling", 394, 4, 122, WorkroomPickerUi.Text("bulk_recycle"), AddFiltered);
        MakeFilters();
        for (var i = 0; i < rows.Length; i++) rows[i] = MakeRow(i);
        previous = Button(body.transform, "Previous", 12, 160, 48, "↑", () => { FinishNumber(); if (selectedTab) chosenPage--; else page--; RenderRows(); });
        next = Button(body.transform, "Next", 468, 160, 48, "↓", () => { FinishNumber(); if (selectedTab) chosenPage++; else page++; RenderRows(); });
        pageLabel = Label("ListPage", "", 68, 160, 392, 26, 11); pageLabel.alignment = TextAlignmentOptions.Center;
        for (var i = 0; i < materialButtons.Length; i++)
        {
            var index = i;
            materialButtons[i] = Button(body.transform, "Material" + i, 12 + i * 102, 192, 96,
                MaterialName(Recycling.MaterialIds[i]), () => { FinishNumber(); materialIndex = index; Requote(true); });
            WorkroomPanelSkin.Style(materialButtons[i], WorkroomPanelSkin.SkinStyle.Ghost, true);
        }
        summary = Label("BatchSummary", "", 12, 224, 504, 48, 10); WorkroomPanelSkin.Label(summary, 10.5f, .7f);
        summary.richText = false;
        var hint = Label("Hint", Text("hint"), 18, 314, 134, 70, 10);
        hint.richText = false;
        hint.overflowMode = TextOverflowModes.Truncate;
        ghostRoot = UiElements.New("RecyclingDragPreview", canvas.transform);
        ghost = UiElements.Image(ghostRoot.transform, "Icon", Color.white, false);
        ghost.preserveAspect = true;
        ghostRoot.SetActive(false);
        root.SetActive(false);
    }

    private GameObject Button(Transform parent, string name, float x, float y, float width, string text, Action action)
    {
        var b = WorkroomPanelSkin.Button(canvas, parent, name, text, font, 12, () =>
        {
            if (!Open || busy || epoch != owner.Placement.Storage.State.Epoch) return;
            if (revision != owner.Placement.Storage.State.Revision) { Refresh(); return; }
            action();
        });
        UiElements.Place(b, x, y, width, 26);
        WorkroomPanelSkin.Style(b, WorkroomPanelSkin.SkinStyle.Ghost);
        return b;
    }
    private TextMeshProUGUI Label(string name, string text, float x, float y, float width, float height, int size)
    {
        var label = UiElements.Text(name == "Hint" ? root.transform : body.transform, name, text, font, size, true);
        label.enableWordWrapping = true;
        label.alignment = TextAlignmentOptions.TopLeft;
        WorkroomPanelSkin.Label(label, size, .7f);
        UiElements.Place(label.gameObject, x, y, width, height);
        return label;
    }
    private Row MakeRow(int index)
    {
        var row = new Row();
        row.Root = UiElements.Image(body.transform, "RecyclingRow" + index,
            new Color(.118f, .161f, .141f, .95f), false).gameObject;
        UiSurfaceAssets.Fill(row.Root.GetComponent<Image>());
        UiElements.Place(row.Root, 12, 34 + index * 42, 504, 38);
        WorkroomPanelSkin.Panel(row.Root, "IconBackground", 4, 3, 32, 32, new Color(.165f,.220f,.192f,1), 5);
        row.Icon = UiElements.Image(row.Root.transform, "Icon", Color.white, false);
        row.Icon.preserveAspect = true;
        UiElements.Place(row.Icon.gameObject, 4, 3, 32, 32);
        row.Label = UiElements.Text(row.Root.transform, "Description", "", font, 10, true);
        row.Label.richText = false; row.Label.enableWordWrapping = true;
        WorkroomPanelSkin.Label(row.Label, 10, .7f);
        row.Minus = Button(row.Root.transform, "Minus", 300, 6, 28, "−", () => Change(row.Group, -1));
        row.Number = Button(row.Root.transform, "Quantity", 332, 6, 82, "", () => StartNumber(row.Group));
        row.Plus = Button(row.Root.transform, "Plus", 462, 6, 36, "+", () => Change(row.Group, 1));
        row.Remove = Button(row.Root.transform, "Remove", 450, 6, 48, "×", () => SetCount(row.Group, 0));
        UiElements.Place(row.Minus, 300, 6, 28, 24); UiElements.Place(row.Number, 332, 6, 82, 24);
        UiElements.Place(row.Remove, 450, 6, 48, 24);
        return row;
    }
    private static string Source(WorkroomStorageState.Record r) => Text(r.Place == "room" ? "source_room" : r.Place == "box" ? "source_box" : "source_slot");
    private int Count(Group group) => group.Records.Count(r => selected.Contains(r.Id));
    private bool Current => Open && epoch == owner.Placement.Storage.State.Epoch && revision == owner.Placement.Storage.State.Revision;

    internal void Show()
    {
        Clear(); runtime.OpenPreview(); epoch = owner.Placement.Storage.State.Epoch; revision = -1;
        page = chosenPage = 0; selectedTab = filtersOpen = false; stagedId = null;
        filter.Reset(); query = pendingQuery = ""; search.SetTextWithoutNotify("");
        root.SetActive(true); root.transform.SetAsLastSibling(); Refresh();
    }
    private void Refresh()
    {
        if (!Open) return;
        if (epoch != owner.Placement.Storage.State.Epoch) { Close(); return; }
        editing = null;
        groups.Clear();
        foreach (var r in owner.Placement.Storage.State.Items.Where(BatchRecyclingAdapter.Available)
            .OrderBy(r => r.Place == "room" ? 0 : r.Place == "box" ? 1 : 2).ThenBy(r => r.Id, StringComparer.Ordinal))
        {
            var group = groups.FirstOrDefault(g => g.First.Place == r.Place && g.First.Item.Value == r.Item.Value &&
                g.First.Item.DisplayName == r.Item.DisplayName && ItemSnapshotFacts.SameRecyclingSpec(g.First.Item, r.Item));
            if (group == null) { group = new Group(); groups.Add(group); }
            group.Records.Add(r);
        }
        var available = groups.SelectMany(g => g.Records).Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var removed = selected.RemoveWhere(id => !available.Contains(id));
        var staged = uiState.At(WorkroomComponentAssembly.Disassembly);
        if (stagedId != staged?.Id)
        {
            stagedId = staged?.Id;
            if (staged != null && BatchRecyclingAdapter.Available(staged)) selected.Add(staged.Id);
        }
        revision = owner.Placement.Storage.State.Revision; locale = LanguageText.LocaleCode;
        CaptureCandidates();
        Requote();
        if (removed > 0) owner.Placement.Storage.NotifyText(Text("changed"));
    }
    private void Change(Group? group, int delta)
    {
        FinishNumber();
        if (group == null || !Current) return;
        if (group.Candidates.Count != 0) { AddCandidate(group); return; }
        SetCount(group, Count(group) + delta);
    }
    private void SetCount(Group? group, int count)
    {
        if (group == null || !Current) return;
        editing = null;
        count = Math.Clamp(count, 0, group.Records.Count);
        var current = Count(group);
        if (count < current)
            foreach (var r in group.Records.Where(r => selected.Contains(r.Id)).Reverse().Take(current - count)) selected.Remove(r.Id);
        else
            foreach (var r in group.Records.Where(r => !selected.Contains(r.Id)).Take(count - current)) selected.Add(r.Id);
        Requote(true);
    }
    internal bool Add(IReadOnlyList<string> ids, long generation)
    {
        if (!Open || busy || generation != epoch || generation != owner.Placement.Storage.State.Epoch) return false;
        if (revision != owner.Placement.Storage.State.Revision) Refresh();
        if (!Current) return false;
        var records = ids.Distinct(StringComparer.Ordinal).Select(owner.Placement.Storage.State.Find).ToArray();
        if (records.Length == 0 || records.Any(r => r == null || !BatchRecyclingAdapter.Available(r)))
        { owner.Placement.Storage.NotifyText(Text("pick_failed")); return false; }
        FinishNumber();
        foreach (var r in records) selected.Add(r!.Id);
        Requote(true); return true;
    }
    internal int AddBatch(IReadOnlyList<string> ids, long generation)
    {
        var before = selected.Count;
        return Add(ids, generation) ? selected.Count - before : -1;
    }
    private void Requote(bool explicitOpen = false)
    {
        if (explicitOpen) runtime.OpenPreview();
        plan = selected.Count == 0 ? null : runtime.Preview(selected.OrderBy(id => id, StringComparer.Ordinal).ToArray(),
            Recycling.MaterialIds[materialIndex], epoch);
        RenderRows(); RenderSummary();
        if (plan != null && !plan.Allowed) owner.Placement.Storage.NotifyText(Text(plan.Reason));
    }
    private void RenderRows()
    {
        var visible = selectedTab ? groups.Where(g => Count(g) > 0).ToArray() : AvailableGroups();
        var current = Math.Clamp(selectedTab ? chosenPage : page, 0, Math.Max(0, (visible.Length - 1) / rows.Length));
        if (selectedTab) chosenPage = current; else page = current;
        for (var i = 0; i < rows.Length; i++) RenderRow(rows[i], visible.ElementAtOrDefault(current * rows.Length + i), selectedTab);
        foreach (var row in rows) row.Root.SetActive(!filtersOpen && row.Group != null);
        filters.SetActive(filtersOpen); PaintFilters();
        pageLabel.text = Text("page", current + 1, Math.Max(1, (visible.Length + rows.Length - 1) / rows.Length));
        if (!selectedTab && !candidatesComplete) pageLabel.text += " · " + WorkroomPickerUi.Text("incomplete_sources");
        previous.GetComponent<Button>().interactable = !filtersOpen && current > 0;
        next.GetComponent<Button>().interactable = !filtersOpen && (current + 1) * rows.Length < visible.Length;
        WorkroomPanelSkin.Selected(tabs[0], !selectedTab); WorkroomPanelSkin.Selected(tabs[1], selectedTab);
        tabs[0].GetComponentInChildren<TextMeshProUGUI>().text = LanguageText.Get("workroom.recycle.filters") + (filtersOpen ? " -" : " +");
        tabs[1].GetComponentInChildren<TextMeshProUGUI>().text = Text("selected") + " " + selected.Count;
        bulk.GetComponent<Button>().interactable = candidatesComplete && FilteredCandidates().Any(c => !selected.Contains(c.Id) &&
            BatchRecyclingAdapter.Eligible(c.Item) &&
            owner.Placement.Reason(WorkroomComponentAssembly.Disassembly, c).Length == 0);
    }
    private void RenderRow(Row row, Group? group, bool picked)
    {
        row.Group = group; row.Root.SetActive(group != null);
        if (group == null) return;
        var item = picked ? group.First.Item : group.Candidates[0].Item;
        row.Icon.sprite = WorkroomInventoryUi.Icon(item);
        var count = Count(group);
        row.Label.text = Text(picked ? "selected_line" : "source_line", item.DisplayName,
            WorkroomComponentTemplates.Text(item.Broken ? "broken_short" : "intact_short"),
            picked ? Source(group.First) : group.Candidates[0].SourceName, item.Value,
            picked ? count : group.Candidates.Count(c => !selected.Contains(c.Id)));
        row.Plus.GetComponent<Button>().interactable = picked ? count < group.Records.Count : group.Candidates.Any(c =>
            !selected.Contains(c.Id) && owner.Placement.Reason(WorkroomComponentAssembly.Disassembly, c).Length == 0);
        row.Minus.SetActive(picked); row.Number.SetActive(picked); row.Remove.SetActive(picked);
        UiElements.Place(row.Label.gameObject, 42, 1, picked ? 250 : 408, 36);
        UiElements.Place(row.Plus, picked ? 418 : 462, 6, picked ? 28 : 36, 24);
        if (picked)
        {
            row.Minus.GetComponent<Button>().interactable = count > 0;
            row.Number.GetComponentInChildren<TextMeshProUGUI>().text = ReferenceEquals(editing, group) ? numberText + "_" : count.ToString();
        }
        UiFonts.Require((row.Label.text) + (row.Label.text));
    }
    private void RenderSummary()
    {
        for (var i = 0; i < 5; i++) WorkroomPanelSkin.Selected(materialButtons[i], i == materialIndex);
        summary.text = plan?.Summary ?? Text("empty");
        clear.GetComponent<Button>().interactable = selected.Count != 0;
        UiFonts.Require((summary.text) + (summary.text));
    }
    internal void Commit()
    {
        FinishNumber();
        if (!Current || busy || plan?.Allowed != true || lastCommitFrame == Time.frameCount) return;
        var command = plan; plan = null; lastCommitFrame = Time.frameCount; busy = true;
        try
        {
            if (runtime.Confirm(command.Token) == BatchRecyclingOutcome.Committed) { selected.Clear(); audio.Play("recycle"); }
            else audio.Play("warning");
        }
        finally { busy = false; Refresh(); }
    }
    private void StartNumber(Group? group)
    {
        FinishNumber();
        if (group == null || !Current) return;
        editing = group; numberText = Count(group).ToString(); replaceNumber = true;
        keyboardOwned = true; neutralFrames = 0; RenderRows(); RenderSummary();
    }
    private void FinishNumber()
    {
        var group = editing; editing = null;
        if (group != null && Current) SetCount(group, int.TryParse(numberText, out var count) ? count : 0);
    }
    private void SampleInput()
    {
        if (editing != null) { keyboardOwned = true; neutralFrames = 0; }
        if (inputFrame == Time.frameCount) return;
        inputFrame = Time.frameCount;
        if (!keyboardOwned || editing != null) return;
        var neutral = WorkroomNativeContext.InputNeutral() && Input.compositionString.Length == 0;
        neutralFrames = neutral ? neutralFrames + 1 : 0;
        if (neutralFrames >= 2) keyboardOwned = false;
    }
    internal void UpdateInput(bool allowed, bool front)
    {
        UpdateSearch(allowed && front);
        SampleInput();
        if (editing == null) return;
        var row = rows.FirstOrDefault(r => ReferenceEquals(r.Group, editing));
        if (!allowed || row == null || Input.GetMouseButtonDown(0) && (!front ||
            !RectTransformUtility.RectangleContainsScreenPoint(UiElements.Rect(row.Number), Input.mousePosition, null)))
        { FinishNumber(); return; }
        if (readFrame == Time.frameCount || Input.compositionString.Length != 0) return;
        readFrame = Time.frameCount;
        foreach (var c in Input.inputString)
        {
            if (c == '\r' || c == '\n') { FinishNumber(); break; }
            if (c == '\b') { numberText = replaceNumber || numberText.Length == 0 ? "" : numberText[..^1]; replaceNumber = false; }
            else if (c is >= '0' and <= '9')
            {
                var next = (replaceNumber ? "" : numberText) + c;
                if (!int.TryParse(next, out _)) continue;
                numberText = next; replaceNumber = false;
            }
        }
        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) FinishNumber();
        RenderRows(); RenderSummary();
    }
    internal void Update()
    {
        SampleInput();
        if (!Open) return;
        if (epoch != owner.Placement.Storage.State.Epoch) { Close(); return; }
        if (revision != owner.Placement.Storage.State.Revision || locale != LanguageText.LocaleCode ||
            candidateGeneration != owner.Placement.Generation || seenSources != uiState.SourceRevision) Refresh();
    }
    private void Clear() { editing = null; selected.Clear(); plan = null; runtime.ResetPreviews(); CancelPreview(); }
    internal void Close()
    {
        if (!Open && selected.Count == 0 && plan == null && editing == null) return;
        BlurSearch(); filtersOpen = false;
        Clear(); stagedId = null; OwnedUiCleanup.Deactivate(root);
    }
    internal void Release() { Close(); keyboardOwned = false; groups.Clear(); OwnedUiCleanup.Deactivate(ghostRoot); }
    internal void CancelPreview() => OwnedUiCleanup.Deactivate(ghostRoot);
    internal void RoomPreview(Sprite? sprite, Vector2 position, Vector2 size, Color color, int orientation, bool flipped, bool visible)
    {
        if (!Open || !visible || !UiElements.Alive(sprite)) { CancelPreview(); return; }
        ghost.sprite = sprite; ghost.color = color;
        var rect = UiElements.Rect(ghostRoot);
        rect.anchorMin = rect.anchorMax = new Vector2(.5f, .5f); rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = position; rect.sizeDelta = size;
        WorkroomItemSprite.Pose(ghost, orientation, flipped, size);
        ghostRoot.transform.SetAsLastSibling(); ghostRoot.SetActive(true);
    }
}
