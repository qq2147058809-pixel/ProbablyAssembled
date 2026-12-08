#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using PCExpansion.Logic.Collection;
using PCExpansion.Presentation.Collection;

namespace PCExpansion;

/// <summary>Fixed exhibition layout. Storage events dirty text; only visible gestures animate.</summary>
internal sealed partial class CollectionRoomView : IDisposable
{
    private readonly WorkroomDriver owner;
    private readonly WorkroomUiContext context;
    private readonly CollectionRoomRuntime runtime;
    private CollectionRoomRuntime.View roomPreview;
    internal CollectionRoomView(WorkroomDriver owner)
    { this.owner = owner; context = owner.UiContext; runtime = owner.CollectionRoom; }
    private const int Order = 32620;
    private static readonly Color Cover = new(.07f,.10f,.12f,1);
    private readonly CollectionNavigation navigation = new();
    private readonly List<Button> buttons = new();
    private sealed class CaseView
    {
        internal Image Item, Silhouette;
        internal float Width;
        internal GameObject Root, Selection;
        internal TextMeshProUGUI Name, Unknown;
    }
    private readonly List<CaseView> cases = new();
    private CollectionRoomAssets art;
    private EntryOutlineView doorHover;
    private CaseView nearCase;
    private Canvas canvas;
    private GameObject space, overview, closeup, plaque;
    private Image backdrop, fade;
    private TMP_FontAsset font;
    private TextMeshProUGUI nearStory, nearStatus, notice;
    private ScrollRect storyScroll;
    private GameObject storyUp, storyDown;
    private RectTransform storyContent;
    private const float StoryWidth = 540, StoryHeight = 300;
    private int storySlot = -1;
    private (int Width, int Height) fittedScreen;
    private Button display, withdraw;
    private Action exit;
    private bool built, disposing, visible, interactive, dirty = true, commandBusy;
    private (bool Enabled, bool Closeup, bool Moving, bool Display, bool Withdraw)? appliedControls;
    private long generation, renderedEpoch, renderedRevision;
    private int lastCommandFrame = -1;
    private CollectionPresentation.Snapshot snapshot;

    internal bool Alive => built && !disposing && UiElements.Alive(canvas) &&
        (doorHover?.Alive ?? false) &&
        UiElements.Alive(space) && UiElements.Alive(overview) && UiElements.Alive(closeup) &&
        UiElements.Alive(backdrop) && UiElements.Alive(fade) && UiElements.Alive(display) &&
        UiElements.Alive(withdraw) &&
        UiElements.Alive(storyScroll) && UiElements.Alive(storyContent);

    internal void Build(Action returnToWorkroom)
    {
        exit = returnToWorkroom;
        var text = new List<string>();
        foreach (var definition in CollectionCatalog.All)
            foreach (var suffix in new[] { "name", "description", "effect", "clue" })
                text.Add(LanguageText.Get("collection." + definition.TypeId.Substring("pcrepair.collection.".Length) + "." + suffix));
        foreach (var key in UiKeys) text.Add(Text(key));
        text.Add(LanguageText.Get("collection.plaque.title")); text.Add(LanguageText.Get("collection.plaque.body"));
        text.Add(LanguageText.Get("collection.letter.sponsor.body")); text.Add(LanguageText.Get("collection.letter.sponsor.signature"));
        foreach (var key in new[] { "unavailable", "contracts", "capacity" }) text.Add(LanguageText.Get("collection.lock." + key));
        text.Add(LanguageText.Get("collection.lock.details", 0, "—"));
        font = UiFonts.Require((Text("title")) + (string.Join("", text) + "Esc0123456789 /？—>…↑↓\n"));
        art = new CollectionRoomAssets();
        art.Load();
        canvas = UiElements.NewCanvas("PCExpansion.CollectionRoom", Order);
        context.Attach(canvas);
        canvas.gameObject.SetActive(false);
        backdrop = UiElements.Image(canvas.transform, "Cover", Cover, true);
        UiElements.Stretch(backdrop.gameObject);
        space = UiElements.New("CollectionReference", canvas.transform);
        var rect = UiElements.Rect(space);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f,.5f);
        rect.sizeDelta = new Vector2(1280,720); rect.anchoredPosition = Vector2.zero;
        overview = UiElements.New("Overview", space.transform);
        UiElements.Stretch(overview);
        Picture(overview.transform, "Background", "collection_overview_background", 0, 0, 1280, 720);
        var door = MakeButton(overview.transform, "ExitDoor", "", 20, 66, 110, 165, returnToWorkroom, true);
        doorHover = new EntryOutlineView(art.Get("collection_overview_background"), new Color(1f,.82f,.2f,1));
        doorHover.AddRoom(door, new[] {
            new Vector2(22,229), new Vector2(22,91), new Vector2(37,71),
            new Vector2(53,67), new Vector2(100,67), new Vector2(119,83),
            new Vector2(128,101), new Vector2(128,229)
        }, overview.transform, null, () => LanguageText.Get("serverroom.m1.exit"));
        for (var i = 0; i < 15; i++)
        {
            var index = i;
            var placement = CollectionRoomPresentation.OverviewCase(i);
            cases.Add(BuildCase(overview.transform, "Case" + i,
                placement.X, placement.Y, placement.Width, false, () => Select(index)));
        }
        closeup = UiElements.New("Closeup", space.transform);
        UiElements.Stretch(closeup);
        Picture(closeup.transform, "Background", "collection_closeup_background", 0, 0, 1280, 720);
        nearCase = BuildCase(closeup.transform, "Case", 90, 180, 430, true, null);
        Picture(closeup.transform, "StoryPanel", "collection_story_panel", 546, 126, 674, 505);
        nearStatus = Label(closeup.transform, "State", "", 574, 146, 618, 48, 17, true);
        nearStatus.alignment = TextAlignmentOptions.Center;
        nearStatus.color = new Color(.933f,.918f,.867f,1);
        BuildStoryScroll();
        storyUp = MakeButton(closeup.transform, "StoryUp", "↑", 1164, 218, 28, 32, () => ScrollStory(100));
        storyDown = MakeButton(closeup.transform, "StoryDown", "↓", 1164, 472, 28, 32, () => ScrollStory(-100));
        MakeButton(closeup.transform, "PreviousCase", "◀", 114, 641, 72, 32, () => StepCase(-1));
        MakeButton(closeup.transform, "NextCase", "▶", 422, 641, 72, 32, () => StepCase(1));
        MakeButton(closeup.transform, "Close", "Esc", 1194, 20, 60, 32, Back);
        BuildCompletionPlaque();
        display = MakeButton(closeup.transform, "Display", Text("display"), 787, 550, 192, 32, () => Command(0)).GetComponent<Button>();
        withdraw = MakeButton(closeup.transform, "Withdraw", Text("withdraw"), 787, 550, 192, 32, () => Command(1)).GetComponent<Button>();
        notice = Label(closeup.transform, "Notice", "", 574, 529, 618, 28, 15, true);
        notice.alignment = TextAlignmentOptions.Center;
        fade = UiElements.Image(canvas.transform, "CloseupFade", new Color(0,0,0,0), true);
        UiElements.Stretch(fade.gameObject);
        fade.gameObject.SetActive(false);
        // Subscription holds only this view. Dispose detaches it before native cleanup.
        owner.CollectionEffects.Changed += Invalidate;
        built = true;
        EnsureOverlay();
    }

    private static readonly string[] UiKeys = { "title", "display", "withdraw", "store_first", "repair_take_back", "repair_workroom", "unknown",
        "Missing", "Reserved", "Pending", "Broken", "Displayed", "Stored", "Installed", "External", "unavailable", "failed", "locked",
        "section_story", "section_clue", "section_effect", "section_letter" };
    private static string Text(string key, params object[] values) => LanguageText.Get("collection.ui." + key, values);
    internal void Invalidate() => dirty = true;

    private TextMeshProUGUI Label(Transform parent, string name, string text, float x, float y, float w, float h, float size, bool wrap = false)
    {
        var label = UiElements.Text(parent, name, text, font, size, true);
        label.fontSize = size; label.enableWordWrapping = wrap;
        if (wrap) label.alignment = (TextAlignmentOptions)257;
        UiElements.Place(label.gameObject, x, y, w, h);
        return label;
    }

    private static T Component<T>(GameObject go) where T : UnityEngine.Component =>
        go.AddComponent<T>() ?? throw new InvalidOperationException("收藏室组件未就绪：" + typeof(T).Name);

    private static Image Panel(Transform parent, string name, float x, float y, float w, float h, Color color)
    {
        var image = UiElements.Image(parent, name, color, false);
        UiElements.Place(image.gameObject, x, y, w, h);
        return image;
    }

    private Image Picture(Transform parent, string name, string asset, float x, float y, float w, float h)
    {
        var image = Panel(parent, name, x, y, w, h, Color.white);
        image.sprite = art.Get(asset); image.preserveAspect = true;
        return image;
    }

    private CaseView BuildCase(Transform parent, string name, float x, float y, float width, bool near, Action click, bool gallery = false)
    {
        var glass = art.Get("collection_case_glass");
        var basis = art.Get("collection_case_base");
        var glassHeight = width * glass.rect.height / glass.rect.width;
        var baseHeight = width * basis.rect.height / basis.rect.width;
        var baseTop = glassHeight - width * .12f;
        var height = baseTop + baseHeight;
        var root = click == null ? UiElements.New(name, parent) :
            MakeButton(parent, name, "", x, y, width, height, click, true);
        UiElements.Place(root, x, y, width, height);
        var view = new CaseView { Root = root, Width = width };
        // The frame includes an opaque rear shelf rail. Draw it behind exhibits;
        // the measured safe area keeps exhibits clear of the front frame.
        Picture(root.transform, "Base", "collection_case_base", 0, baseTop, width, baseHeight);
        Picture(root.transform, "Glass", "collection_case_glass", 0, 0, width, glassHeight);
        view.Item = Panel(root.transform, "ExhibitedItem", 0, 0, 1, 1, Color.white);
        view.Item.gameObject.SetActive(false);
        view.Silhouette = Panel(root.transform, "UnknownSilhouette", 0, 0, 1, 1, new Color(0,0,0,.65f));
        view.Silhouette.gameObject.SetActive(false);
        view.Unknown = Label(root.transform, "Unknown", "？", width*.18f, width*.17f, width*.64f, width*.35f, near ? 64 : 29);
        view.Unknown.alignment = TextAlignmentOptions.Center;
        view.Unknown.color = new Color(.78f,.75f,.63f,.7f);
        view.Name = Label(root.transform, "Name", "", width*.14f, baseTop+baseHeight*.44f, width*.68f, baseHeight*.25f, near ? 22 : 12);
        if (gallery)
        {
            // The metal face spans x=67..417 and y=84..132 on the 512×192 base.
            var unit = width / basis.rect.width;
            UiElements.Place(view.Name.gameObject, 70 * unit, baseTop + 84 * unit, 344 * unit, 49 * unit);
        }
        view.Name.alignment = TextAlignmentOptions.Center;
        view.Name.color = new Color(.94f,.88f,.66f,1);
        view.Name.enableAutoSizing = true;
        view.Name.fontSizeMin = near ? 16 : 8;
        view.Name.fontSizeMax = near ? 22 : 12;
        view.Selection = UiElements.New("Selection", root.transform);
        UiElements.Stretch(view.Selection);
        var gold = new Color(.93f,.73f,.30f,.85f);
        Panel(view.Selection.transform, "Top", 0, 0, width, 2, gold);
        Panel(view.Selection.transform, "Bottom", 0, height-2, width, 2, gold);
        Panel(view.Selection.transform, "Left", 0, 0, 2, height, gold);
        Panel(view.Selection.transform, "Right", width-2, 0, 2, height, gold);
        view.Selection.SetActive(false);
        return view;
    }

    private void BuildCompletionPlaque()
    {
        plaque = UiElements.New("CompletionPlaque", overview.transform);
        // Centre the visible metal face on the middle wall panel, above the first row of cases.
        const float width = 244, height = 200;
        UiElements.Place(plaque, 646 - width / 2, 4, width, height);
        var plate = Picture(plaque.transform, "Art", "collection_plaque", 0, 0, width, height);
        plate.preserveAspect = false;

        // The 320 x 160 sprite includes transparent padding. Both text boxes sit inside the rim.
        AddText("Title", LanguageText.Get("collection.plaque.title"), 53, 27, 11, 17, FontStyles.Bold);
        AddText("Body", LanguageText.Get("collection.plaque.body"), 82, 62, 10, 14, FontStyles.Normal);

        void AddText(string name, string text, float top, float boxHeight, float minSize, float maxSize, FontStyles style)
        {
            const float inset = 18;
            var label = Label(plaque.transform, name, text, inset, top, width - 2 * inset, boxHeight, maxSize, true);
            label.alignment = TextAlignmentOptions.Center;
            label.fontStyle = style;
            label.fontSizeMin = minSize;
            label.fontSizeMax = maxSize;
            label.enableAutoSizing = true;
        }
    }

    private void BuildStoryScroll()
    {
        var root = UiElements.New("StoryScroll", closeup.transform);
        UiElements.Place(root, 566, 208, StoryWidth+24, StoryHeight);
        storyScroll = Component<ScrollRect>(root);
        var viewport = Panel(root.transform, "Viewport", 0, 0, StoryWidth+24, StoryHeight, new Color(0,0,0,.01f));
        viewport.raycastTarget = true;
        Component<RectMask2D>(viewport.gameObject);
        var content = UiElements.New("Content", viewport.transform);
        UiElements.Place(content, 0, 0, StoryWidth+24, StoryHeight);
        storyContent = UiElements.Rect(content);
        nearStory = Label(content.transform, "StoryAndEffect", "", 12, 10, StoryWidth, StoryHeight-20, 18, true);
        nearStory.alignment = TextAlignmentOptions.TopLeft;
        nearStory.richText = true;
        nearStory.fontStyle = FontStyles.Normal;
        nearStory.lineSpacing = 4;
        storyScroll.viewport = UiElements.Rect(viewport.gameObject);
        storyScroll.content = storyContent;
        storyScroll.horizontal = false; storyScroll.vertical = true;
        storyScroll.movementType = ScrollRect.MovementType.Clamped;
        storyScroll.inertia = false; storyScroll.scrollSensitivity = 35;
    }

    private void ScrollStory(float delta)
    {
        var distance = storyContent.sizeDelta.y - StoryHeight;
        if (distance <= 0) return;
        storyScroll.StopMovement();
        storyScroll.verticalNormalizedPosition = Mathf.Clamp01(storyScroll.verticalNormalizedPosition + delta/distance);
    }

    private GameObject MakeButton(Transform parent, string name, string text, float x, float y, float w, float h, Action action, bool invisible = false)
    {
        var token = generation;
        Action guarded = () =>
        {
            try
            {
                if (!context.IsCurrent || token != generation || !built || disposing || !visible || !interactive || dirty ||
                    navigation.Moving || commandBusy || !owner.CollectionCommandsAllowed) return;
                action();
            }
            catch (Exception ex) { owner.CollectionInputFailed(ex); }
        };
        var go = invisible ? UiElements.Button(canvas, parent, name, Color.clear, guarded) :
            WorkroomPanelSkin.Button(canvas, parent, name, text, font, name == "Close" ? 14 : 17, guarded,
                museum: name != "Close", playClickSound: false);
        UiElements.Place(go,x,y,w,h);
        buttons.Add(go.GetComponent<Button>());
        if (invisible && text.Length > 0)
        {
            var padding = Math.Min(12, w*.125f);
            Label(go.transform, "Label", text, padding, 2, w-padding*2, h-4, 18);
        }
        return go;
    }

    private void Select(int index)
    {
        if (navigation.Moving || navigation.Closeup || index is < 0 or >= 15) return;
        var entering = navigation.Click(index);
        if (entering)
        {
            runtime.OpenPreview();
            ClearFocus();
        }
        owner.RoomAudio.Play(entering ? "collection_focus" : "collection_select");
        RefreshSelection();
    }

    private void StepCase(int direction)
    {
        if (!interactive || commandBusy || !navigation.Closeup || navigation.Moving) return;
        navigation.Step(direction);
        runtime.OpenPreview();
        owner.RoomAudio.Play(direction < 0 ? "collection_back" : "collection_focus");
        RefreshSelection();
    }

    private void Back()
    {
        if (navigation.Moving) return;
        ClearFocus();
        var leavingCloseup = navigation.Closeup;
        runtime.ResetPreviews(); roomPreview = null;
        if (navigation.Escape(Time.frameCount))
        {
            if (navigation.Gallery) SwitchHall(false);
            else exit?.Invoke();
        }
        else if (leavingCloseup && navigation.Moving) owner.RoomAudio.Play("collection_back");
    }

    internal void Render(bool show, bool allow)
    {
        if (!show)
        {
            if (visible)
            {
                doorHover?.Update(false, false);
                appliedControls = null;
                runtime.ResetPreviews(); roomPreview = null;
                ClearFocus(); navigation.Reset(); dirty = true; notice.text = ""; storySlot = -1;
                storyScroll.StopMovement();
                canvas.gameObject.SetActive(false);
            }
            visible = interactive = false;
            return;
        }
        if (!visible)
        {
            runtime.OpenPreview();
            canvas.gameObject.SetActive(true);
        }
        var screen = (Width: Screen.width, Height: Screen.height);
        if (!visible || fittedScreen != screen)
        {
            WorkroomView.Fit(space, new Rect(0, 0, screen.Width, screen.Height));
            fittedScreen = screen;
        }
        visible = true;
        interactive = allow && owner.CollectionCommandsAllowed;
        ObserveGalleryPackage();
        if (dirty) Refresh();
        if (interactive && Input.GetKeyDown(KeyCode.Escape))
        {
            Back();
        }
        if (interactive && navigation.Closeup && !navigation.Moving)
        {
            if (Input.GetKeyDown(KeyCode.LeftArrow)) StepCase(-1);
            else if (Input.GetKeyDown(KeyCode.RightArrow)) StepCase(1);
        }
        var neutral = WorkroomNativeContext.InputNeutral() && !Input.GetKey(KeyCode.Escape) &&
            !Input.GetKeyDown(KeyCode.Escape) && !Input.GetKeyUp(KeyCode.Escape);
        navigation.Tick(Time.unscaledDeltaTime, neutral);
        if (navigation.Moving) fade.color = new Color(0, 0, 0, navigation.Opacity);
        var enabled = interactive && !navigation.Moving && !commandBusy;
        doorHover?.Update(enabled && !navigation.Closeup, false);
        var canConfirm = enabled && owner.CollectionEffects.Current.Ready;
        ApplyControls(enabled, navigation.Closeup, navigation.Moving,
            canConfirm && runtime.CanConfirm(roomPreview?.Token, CollectionRoomAction.Display),
            canConfirm && runtime.CanConfirm(roomPreview?.Token, CollectionRoomAction.Withdraw));
        // Only the visible closeup's controls need pointer feedback.
        if (navigation.Closeup) WorkroomPanelSkin.Update(canvas, enabled);
    }

    private void ApplyControls(bool enabled, bool near, bool moving, bool canDisplay, bool canWithdraw)
    {
        var next = (enabled, near, moving, canDisplay, canWithdraw);
        if (appliedControls == next) return;
        if (appliedControls?.Closeup != near)
        {
            overview.SetActive(!near);
            closeup.SetActive(near);
        }
        if (appliedControls?.Moving != moving) fade.gameObject.SetActive(moving);
        if (appliedControls?.Enabled != enabled)
            foreach (var button in buttons)
                if (!ReferenceEquals(button, display) && !ReferenceEquals(button, withdraw)) button.interactable = enabled;
        if (appliedControls?.Enabled != enabled || appliedControls?.Closeup != near) storyScroll.enabled = enabled && near;
        if (appliedControls?.Display != canDisplay) display.interactable = canDisplay;
        if (appliedControls?.Withdraw != canWithdraw) withdraw.interactable = canWithdraw;
        appliedControls = next;
    }

    private void Refresh()
    {
        snapshot = owner.CollectionEffects.Current.Presentation;
        renderedEpoch = owner.CollectionEffects.Current.Epoch; renderedRevision = owner.CollectionEffects.Current.StorageRevision;
        UpdateHallControls();
        nearCase.Name.enableWordWrapping = navigation.Gallery;
        nearCase.Name.fontSizeMin = navigation.Gallery ? 12 : 16;
        plaque.SetActive(!navigation.Gallery && snapshot.CommemorativePlaqueUnlocked);
        if (navigation.Gallery) RefreshGalleryCases();
        else foreach (var slot in snapshot.Slots) RefreshCase(cases[slot.SlotIndex], slot);
        RefreshSelection();
        if (!owner.CollectionEffects.Current.Ready) notice.text = Text("unavailable");
        dirty = false;
    }

    private static string Name(CollectionPresentation.Slot slot) => slot.NameKey == null ? Text("unknown") : LanguageText.Get(slot.NameKey);
    private static string StateText(CollectionPresentation.Slot slot) => slot.Withdrawal == null ?
        Text(slot.State.ToString()) + (slot.IsBroken && slot.IsDisplayed ? " / " + Text("Displayed") : "") :
        Text("locked") + " / " + LanguageText.Get(slot.Withdrawal.ReasonKey);

    private void RefreshCase(CaseView view, CollectionPresentation.Slot slot)
    {
        view.Name.text = Name(slot);
        view.Unknown.gameObject.SetActive(slot.IsSilhouette);
        view.Silhouette.gameObject.SetActive(slot.IsSilhouette);
        view.Silhouette.sprite = slot.IsSilhouette ? art.Display(slot.TypeId, false) : null;
        // EverObtained does not imply current custody. Stored, installed, pending
        // and external items keep an empty cabinet instead of a fictitious exhibit.
        view.Item.gameObject.SetActive(slot.IsDisplayed);
        view.Item.sprite = slot.IsDisplayed ? art.Display(slot.TypeId, slot.IsBroken) : null;
        PlaceExhibit(view.Item, view.Width);
        PlaceExhibit(view.Silhouette, view.Width);
    }

    private static void PlaceExhibit(Image image, float caseWidth)
    {
        if (image.sprite == null) return;
        var bounds = image.sprite.rect;
        var frame = CollectionRoomPresentation.Exhibit(caseWidth, bounds.width, bounds.height);
        image.preserveAspect = false;
        UiElements.Place(image.gameObject, frame.X, frame.Y, frame.Width, frame.Height);
    }

    private void RefreshSelection()
    {
        if (navigation.Gallery) { RefreshGallerySelection(); return; }
        foreach (var current in snapshot.Slots)
            cases[current.SlotIndex].Selection.SetActive(navigation.HasSelection && current.SlotIndex == navigation.Selected);
        if (!navigation.Closeup && !navigation.Moving) return;
        var slot = snapshot.Slots[navigation.Selected];
        RefreshCase(nearCase, slot);
        nearStatus.text = StateText(slot);
        roomPreview = navigation.HasSelection ? runtime.Preview(slot.TypeId, slot.InstanceId, renderedEpoch) : null;
        var story = FormatStory(slot, CollectionAcquisition.PityText(slot.TypeId));
        display.gameObject.SetActive(slot.CanDisplay);
        withdraw.gameObject.SetActive(slot.IsDisplayed);
        notice.text = slot.EverObtained && slot.IsBroken && slot.IsDisplayed ? Text("repair_take_back") :
            slot.EverObtained && !slot.IsDisplayed && !slot.CanDisplay ? Text("store_first") :
            slot.EverObtained && slot.IsBroken ? Text("repair_workroom") : "";
        LayoutCollectionActions();
        SetStory(story, slot.SlotIndex);
    }

    private void SetStory(string story, int slotIndex)
    {
        nearStory.text = story;
        var labelHeight = Math.Max(StoryHeight-20, nearStory.GetPreferredValues(story, StoryWidth, float.PositiveInfinity).y + 4);
        UiElements.Rect(nearStory.gameObject).sizeDelta = new Vector2(StoryWidth, labelHeight);
        storyContent.sizeDelta = new Vector2(StoryWidth+24, labelHeight+20);
        storyUp.SetActive(labelHeight + 20 > StoryHeight);
        storyDown.SetActive(labelHeight + 20 > StoryHeight);
        storyScroll.StopMovement();
        if (storySlot != slotIndex)
        {
            storyContent.anchoredPosition = Vector2.zero;
            storySlot = slotIndex;
        }
        else
        {
            var position = storyContent.anchoredPosition;
            storyContent.anchoredPosition = new Vector2(0, Mathf.Clamp(position.y, 0, Math.Max(0, labelHeight+20-StoryHeight)));
        }
    }

    private static string FormatStory(CollectionPresentation.Slot slot, string pity)
    {
        var sections = new List<CollectionRoomPresentation.StorySection> {
            new(Text(slot.DescriptionKey == null ? "section_clue" : "section_story"),
                LanguageText.Get(slot.DescriptionKey ?? slot.ClueKey) + pity)
        };
        if (slot.Withdrawal is { } locked)
            sections.Add(new(Text("locked"), LanguageText.Get("collection.lock.details",
                locked.ContractIds.Count, locked.EarliestWithdrawalDay?.ToString() ?? "—")));
        if (slot.EverObtained && slot.TypeId == "pcrepair.collection.sponsor_4070")
            sections.Add(new(Text("section_letter"), LanguageText.Get("collection.letter.sponsor.body") +
                "\n—" + LanguageText.Get("collection.letter.sponsor.signature"), letter: true));
        if (slot.EffectKey != null) sections.Add(new(Text("section_effect"), LanguageText.Get(slot.EffectKey)));
        return CollectionRoomPresentation.Story(sections);
    }

    private void LayoutCollectionActions()
    {
        var actions = new[] { display, withdraw }.Where(button => button.gameObject.activeSelf).ToArray();
        var hasNotice = !string.IsNullOrEmpty(notice.text);
        for (var i = 0; i < actions.Length; i++)
        {
            var frame = CollectionRoomPresentation.Action(i, actions.Length, hasNotice);
            UiElements.Place(actions[i].gameObject, frame.X, frame.Y, frame.Width, frame.Height);
        }
    }

    private void Command(int kind)
    {
        if (lastCommandFrame == Time.frameCount || !owner.CollectionEffects.Current.Ready || !navigation.Closeup) return;
        var action = kind switch
        {
            0 => CollectionRoomAction.Display, 1 => CollectionRoomAction.Withdraw,
            _ => (CollectionRoomAction)(-1)
        };
        var token = roomPreview?.Token;
        if (!runtime.CanConfirm(token, action)) return;
        var selected = navigation.Gallery
            ? (GalleryCatalog.All[navigation.Selected].Id, selectedGalleryRecord)
            : (snapshot.Slots[navigation.Selected].TypeId, snapshot.Slots[navigation.Selected].InstanceId);
        if (token.Facts.Context.TypeId != selected.Item1 || token.Facts.Context.InstanceId != selected.Item2) return;
        lastCommandFrame = Time.frameCount; commandBusy = true;
        CollectionRoomOutcome outcome;
        try { outcome = runtime.Confirm(token, action); }
        finally { commandBusy = false; }

        // The business result is settled before optional UI work. A sound,
        // notice or projection failure never sends this command a second time.
        owner.RoomAudio.Play(outcome == CollectionRoomOutcome.Committed ?
            action == CollectionRoomAction.Display ? "collection_display" : "collection_withdraw" : "collection_warning");
        dirty = true;
        var refreshed = Present("refresh", owner.CollectionEffects.Refresh);
        if (outcome != CollectionRoomOutcome.Committed || !refreshed)
            Present("notice", () => OperationNotices.Show(outcome is CollectionRoomOutcome.Committed or CollectionRoomOutcome.CommittedWithWarning
                ? LanguageText.Get("collection.ui.committed_with_warning") : Text("failed"), allowNativeFallback: false));
    }

    private bool Present(string phase, Action effect)
    {
        try { effect(); return true; }
        catch (Exception error) { runtime.Report("view." + phase, error); return false; }
    }

    internal void EnsureOverlay(LetterboxCanvasBatch batch = null)
    {
        if (!Alive) throw new InvalidOperationException("收藏室覆盖界面已失效。");
        LetterboxCanvasBatch.CollectOrForget(batch, canvas);
        WorkroomView.Overlay(canvas); canvas.sortingOrder = Order;
        backdrop.raycastTarget = true; backdrop.color = Cover;
        backdrop.transform.SetAsFirstSibling(); fade.transform.SetAsLastSibling();
    }

    private void ClearFocus()
    {
        var events = EventSystem.current;
        if (!UiElements.Alive(events) || events.currentSelectedGameObject == null || !UiElements.Alive(canvas)) return;
        for (var current = events.currentSelectedGameObject.transform; current != null; current = current.parent)
            if (current.ReferenceKey() == canvas.transform.ReferenceKey()) { events.SetSelectedGameObject(null); return; }
    }

    public void Dispose()
    {
        appliedControls = null;
        generation++; disposing = true; visible = interactive = false; exit = null;
        runtime.ResetPreviews(); roomPreview = null;
        owner.CollectionEffects.Changed -= Invalidate;
        navigation.Reset();
        var cleanup = new OwnedUiCleanup();
        cleanup.Run("collection.focus", ClearFocus);
        cleanup.Run("collection.stop", () => OwnedUiCleanup.DeactivateCanvas(canvas));
        cleanup.Run("gallery.signs", ClearGallerySigns);
        cleanup.Run("collection.door-hover", () => { doorHover?.Dispose(); doorHover = null; });
        cleanup.Run("collection.skin", () => WorkroomPanelSkin.Forget(canvas));
        cleanup.Run("collection.destroy", () =>
        {
            WorkroomNativeContext.ForgetLetterboxCanvases(canvas, null, null);
            UiElements.Destroy(canvas); canvas = null;
        });
        cleanup.Run("gallery.art", () => { galleryArt?.Dispose(); galleryArt = null; });
        cleanup.Run("collection.art", () => { art?.Dispose(); art = null; });
        cleanup.ThrowIfFailed();
        space = overview = closeup = plaque = null; backdrop = fade = null;
        buttons.Clear(); cases.Clear(); nearCase = null; storyScroll = null; storyContent = null;
        nearStory = nearStatus = notice = null; storySlot = -1;
        snapshot = null; font = null; built = false;
    }
}
