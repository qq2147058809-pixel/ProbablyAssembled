#nullable disable
using System;
using PCExpansion.Presentation.Workroom;
using static PCExpansion.ServerRoomDisplay;
using Forecast = PCExpansion.ServerRoomEconomy.Forecast;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BigInteger = System.Numerics.BigInteger;

using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

using BrowserTone = PCExpansion.ServerRoomBrowserPalette.Tone;

namespace PCExpansion;

/// <summary>机房场景与经营电脑；只读状态，资产操作交给统一命令。</summary>
internal sealed partial class ServerRoomView : IDisposable
{
    private readonly WorkroomDriver owner;
    private readonly WorkroomUiContext context;
    internal ServerRoomView(WorkroomDriver owner) { this.owner = owner; context = owner.UiContext; }
    private const float Width = 1280, Height = 720;
    private const float DoorShiftY = 18, DeskShiftY = 20, RackShiftY = 20;
    private const int Order = 32610;
    private static readonly Color CoverColor = new(.10f, .13f, .14f, 1);
    private static readonly string[] Pages = { "overview", "mining", "trading", "operation" };
    private static readonly string[] FontKeys = {
        "title", "stage", "exit", "computer", "empty", "locked", "preview", "close_hint",
        "computer_title", "overview", "mining", "trading", "operation", "overview_body",
        "mining_body", "trading_body", "operation_body", "slot_body", "locked_body" };
    private static readonly string[] M2FontKeys = {
        "stage", "overview_body", "operation_body", "disabled_body", "enable", "power", "cooling", "paid",
        "full_upgrade", "upgrade_body", "catalog", "catalog_body", "order_row", "order_add", "order_cancel",
        "order_locked", "order_locked_short", "order_unavailable", "order_change", "order_change_selected", "order_cancel_short", "order_replace", "order_change_hint",
        "mining", "server", "machine_name", "not_open", "unavailable", "error", "success", "locked_body",
        "rack_summary", "stopped", "running_locked", "no_machine", "body_sources", "installed", "part_sources",
        "gpu", "cpu", "ram", "take", "rack", "install", "remove", "source_row", "installed_row", "gpu_row",
        "box", "room", "empty_list", "previous", "next", "page", "back", "damaged", "no_slot", "hint" };
    private const int PageSize = 5;
    private enum PanelMode { Computer, Catalog, Rack, Production }
    private sealed class ActionWidget
    {
        internal GameObject Root;
        internal Button Control;
        internal TextMeshProUGUI Label;
        internal Action Action;
        internal bool Allowed, Bound;
        internal BrowserTone? Background, Ink;
    }
    private readonly WorkroomPanelState panelState = new();
    private readonly List<Button> sceneButtons = new(), panelButtons = new();
    private readonly List<TextMeshProUGUI> allLabels = new(), rackLabels = new();
    private readonly List<Image> rackLamps = new();
    private readonly List<string> rackHoverDetails = new();
    private readonly List<Image> rackMachines = new();
    private readonly List<ActionWidget> widgets = new(), sourceRows = new(), installedRows = new();
    private readonly List<TextMeshProUGUI> sourceTexts = new(), installedTexts = new();
    private ActionWidget primaryAction, backAction, takeAction;
    private ActionWidget sourcePrevious, sourceNext, installedPrevious, installedNext, cpuChoice, ramChoice;
    private GameObject actions, lists;
    private TextMeshProUGUI noticeLabel, sourceHeading, installedHeading, sourcePageLabel, installedPageLabel;
    private Canvas canvas;
    private EntryOutlineView sceneHover;
    private GameObject roomSpace, panelSpace, panelMask, panelFace, tabs, slotDiagram;
    private Image backdrop, roomBackground;
    private TextMeshProUGUI panelTitle, panelBody, slotStatus;
    private TMP_FontAsset font;
    private Action returnToWorkroom;
    private bool built, disposing, visible, interactive;
    private int sampleFrame = -1, escapeFrame = -1, generation;
    private int selectedRack = -1, selectedPage, sourcePage, installedPage, lastCommandFrame = -1;
    private string partKind = "cpu", notice = "", selectedOrderId = "";
    private (long? Server, long Storage, bool Ready, string ServerError, long? Orders, long? Supplies,
        string SupplyError, string OrderId, int Cash, int Day, bool Commands, bool Unlocked)? renderedRevision;
    private (bool Ready, bool Laptop, bool Open, bool Blocks, bool Busy, bool Minimized, bool Modal,
        bool TradeInput, bool ProductionInput, bool PolicyInput)? appliedInteraction;
    private PanelMode mode;
    private bool commandBusy, noticeIsError;
    private readonly List<ActionWidget> overviewCards = new(), coinTabs = new(), leaseRows = new();
    private readonly List<TextMeshProUGUI> minerTexts = new();
    private readonly List<ActionWidget> minerPower = new(), minerCoin = new(), minerUp = new(), minerDown = new(), minerConfigure = new();
    private readonly List<GameObject> chartLines = new();
    private GameObject m3Content, overviewPage, miningPage, tradingPage, operationPage, chart, confirmShield, confirmFace;
    private TextMeshProUGUI miningSummary, miningOutput, miningPager, tradingSummary, tradingHint, chartHigh, chartLow, chartDays;
    private TextMeshProUGUI operationSummary, operationUpgrade, operationLease, operationPager, confirmText;
    private TMP_InputField quantity;
    private ActionWidget miningPrevious, miningNext, tradeBuy, tradeSell, tradeAll, operationPower, operationCooling, operationCatalog;
    private ActionWidget operationPrevious, operationNext, leaseThree, leaseFive, leaseSeven, confirmAccept, confirmCancel, rackPower, rackOperate;
    private int selectedCoin, minerPage, leasePage, inputNeutralFrames;
    private string selectedServer = "";
    private bool keyboardOwned;
    private Action confirmation;
    private ActionWidget confirmDetails;
    private string confirmationSummary = "", confirmationDetails = "", confirmationAcceptLabel = "";
    private bool confirmationExpanded, confirmationBrown;
    private string confirmationRun;
    private int confirmationSlot, confirmationDay, confirmationCash;
    private long confirmationRevision, confirmationStorageEpoch, confirmationStorageRevision;
    private static readonly string[] M3FontKeys = {
        "stage", "hint", "overview_summary", "overview_card", "locked_card", "empty_card", "on", "off", "leased", "cannot_run", "unpaid", "manual_stop",
        "mining_summary", "mining_output", "mining_empty", "miner_row", "configure", "all_coin", "priority", "run", "stop",
        "trading_summary", "trading_hint", "quantity_hint", "buy", "sell", "sell_all", "history_days", "cap", "not_ready",
        "lease_row", "lease_button", "lease_choose", "lease_empty", "lease_locked", "lease_terms", "trade_terms", "confirm", "cancel",
        "confirmation_expired", "operation_summary", "upgrade", "operation_hint", "rack_summary", "manage", "running", "stopped",
        "coin.anchor", "coin.matrix", "coin.stellar", "coin.pulse", "coin.singularity" };

    internal bool OwnsTextInput => !disposing && (keyboardOwned || visible && AnyBrowserInputFocused());
    internal bool Alive => LayoutAlive && ButtonsAlive;
    internal bool RootAlive => built && !disposing && UiElements.Alive(canvas);

    private bool LayoutAlive
    {
        get
        {
            if (!RootAlive ||
                !UiElements.Alive(backdrop) ||
                !UiElements.Alive(roomSpace) ||
                !UiElements.Alive(panelSpace) || !UiElements.Alive(panelMask) ||
                !UiElements.Alive(panelFace) || !UiElements.Alive(panelTitle) ||
                !UiElements.Alive(panelBody) || !UiElements.Alive(tabs) ||
                !UiElements.Alive(slotDiagram) || !UiElements.Alive(slotStatus) ||
                !UiElements.Alive(m3Content) || !UiElements.Alive(overviewPage) ||
                !UiElements.Alive(miningPage) || !UiElements.Alive(tradingPage) ||
                !UiElements.Alive(operationPage) || !UiElements.Alive(quantity) ||
                !UiElements.Alive(confirmShield) || !UiElements.Alive(confirmFace) ||
                !UiElements.Alive(browserFrame) || !UiElements.Alive(browserDesktop) ||
                !UiElements.Alive(browserRack) || !UiElements.Alive(browserCatalog) ||
                !UiElements.Alive(browserSidebar) || !UiElements.Alive(coinMenu) ||
                !HardcoreAlive) return false;
            return LaptopVisible || sceneHover == null || UiElements.Alive(roomBackground) && sceneHover.Alive;
        }
    }

    private bool ButtonsAlive
    {
        get
        {
            if (!LaptopVisible && sceneHover != null)
                foreach (var button in sceneButtons) if (!UiElements.Alive(button)) return false;
            foreach (var button in panelButtons) if (!UiElements.Alive(button)) return false;
            return true;
        }
    }

    // The closing gesture remains owned for its frame and two neutral frames.
    internal bool BlocksPanelInput => disposing || panelState.BlocksInput || escapeFrame == Time.frameCount;

    internal void Build(Action returnToWorkroom)
    {
        if (returnToWorkroom == null) throw new ArgumentNullException(nameof(returnToWorkroom));
        if (built || !ReferenceEquals(canvas, null))
            throw new InvalidOperationException("机房界面必须清理完成后才能重新创建。");
        generation++;
        disposing = false;
        this.returnToWorkroom = returnToWorkroom;
        try
        {
            var fontText = Text("slot", 10) + Text("slot_title", 10) + "0123456789Esc×↑↓›▶—";
            foreach (var key in FontKeys) fontText += Text(key);
            foreach (var key in M2FontKeys) fontText += M2(key, Enumerable.Repeat<object>("", 12).ToArray());
            foreach (var key in M3FontKeys) fontText += M3(key, Enumerable.Repeat<object>("", 16).ToArray());
            foreach (var key in WebFontKeys) fontText += Web(key, Enumerable.Repeat<object>("", 12).ToArray());
            font = UiFonts.Require((Text("title")) + (fontText));
            canvas = UiElements.NewCanvas("PCExpansion.ServerRoomRegion", Order);
            context.Attach(canvas);
            canvas.gameObject.SetActive(false);
            backdrop = UiElements.Image(canvas.transform, "Backdrop", CoverColor, true);
            UiElements.Stretch(backdrop.gameObject);
            roomSpace = Space(canvas.transform, "ServerRoomReference");
            // The modal shield spans the screen, including the fitted art's margins.
            panelMask = UiElements.Image(canvas.transform, "PreviewShield", new Color(0, 0, 0, .58f), true).gameObject;
            UiElements.Stretch(panelMask);
            panelSpace = Space(canvas.transform, "ServerRoomPanelReference");
            DrawPanel();
            panelMask.SetActive(false);
            panelFace.SetActive(false);
            built = true;
            EnsureOverlay();
        }
        catch (Exception creationFailure)
        {
            try { Dispose(); }
            catch (Exception cleanupFailure)
            {
                // Retained roots and disposing=true keep callbacks inert for a retry.
                throw new AggregateException("机房界面创建失败，部分资源仍待清理。", creationFailure, cleanupFailure);
            }
            throw;
        }
    }

    internal void Render(bool visible, bool interactive)
    {
        if (!visible && !this.visible && RootAlive)
        {
            // Hidden frames only drain the input tail; they never walk or write UI controls.
            if (sampleFrame != Time.frameCount && (keyboardOwned || panelState.BlocksInput))
            {
                sampleFrame = Time.frameCount;
                var neutral = InputNeutral();
                if (keyboardOwned)
                {
                    inputNeutralFrames = neutral ? inputNeutralFrames + 1 : 0;
                    if (inputNeutralFrames >= 2) keyboardOwned = false;
                }
                panelState.Tick(false, false, false, neutral);
            }
            return;
        }
        if (!LayoutAlive || (visible != this.visible || !appliedInteraction.HasValue) && !ButtonsAlive)
            throw new InvalidOperationException("机房界面尚未就绪或已失效。");
        this.visible = visible;
        this.interactive = visible && interactive && !owner.AudioSettings.BlocksInput;
        var viewport = new Rect(0, 0, Screen.width, Screen.height);
        if (!LaptopVisible) WorkroomView.Fit(roomSpace, viewport);
        WorkroomView.Fit(panelSpace, viewport);
        if (sampleFrame != Time.frameCount)
        {
            sampleFrame = Time.frameCount;
            var focused = AnyBrowserInputFocused();
            if (focused) { keyboardOwned = true; inputNeutralFrames = 0; }
            else if (keyboardOwned)
            {
                if (!InputNeutral()) inputNeutralFrames = 0;
                else if (++inputNeutralFrames >= 2) keyboardOwned = false;
            }
            var escape = this.interactive && panelState.IsOpen && Input.GetKeyDown(KeyCode.Escape) && Input.compositionString.Length == 0;
            var wasOpen = panelState.IsOpen;
            if (escape) escapeFrame = Time.frameCount;
            if (escape && !browserMinimized) { MinimizeBrowser(); escape = false; }
            // A hidden/transitioning preview never retains an open panel.
            // The sound settings overlay disables input without closing the current browser page.
            panelState.Tick(visible, visible && interactive, escape, InputNeutral());
            if (wasOpen && !panelState.IsOpen) { CancelConfirmation(); ClearSelection(); }
        }
        if (LaptopVisible && !panelState.BlocksInput)
        {
            LaptopVisible = false;
            this.visible = visible = false;
            this.interactive = false;
            canvas.sortingOrder = Order;
            roomSpace.SetActive(true);
            backdrop.gameObject.SetActive(true);
        }
        if (canvas.gameObject.activeSelf != visible) canvas.gameObject.SetActive(visible);
        if (visible)
        {
            if (!LaptopVisible) RefreshJiangbaiResident();
            RefreshIfChanged();
        }
        SyncInteraction();
    }

    internal void ClosePanels()
    {
        panelState.Close();
        CancelConfirmation();
        ClearSelection();
        if (disposing) return;
        if (OwnedUiCleanup.IsAlive(panelFace)) panelFace.SetActive(false);
        if (built) SyncInteraction();
    }

    internal void EnsureOverlay(LetterboxCanvasBatch batch = null)
    {
        if (!Alive) throw new InvalidOperationException("机房覆盖界面已失效。");
        LetterboxCanvasBatch.CollectOrForget(batch, canvas);
        WorkroomView.Overlay(canvas);
        canvas.sortingOrder = LaptopVisible ? LaptopOrder : Order;
        backdrop.enabled = true;
        backdrop.gameObject.SetActive(!LaptopVisible);
        backdrop.color = CoverColor;
        backdrop.raycastTarget = true;
        backdrop.transform.SetAsFirstSibling();
        roomSpace.transform.SetSiblingIndex(1);
        panelMask.transform.SetSiblingIndex(2);
        panelSpace.transform.SetAsLastSibling();
    }

    private static string Text(string key, params object[] arguments) =>
        LanguageText.Get("serverroom.m1." + key, arguments);
    private static string M2(string key, params object[] arguments) =>
        LanguageText.Get("serverroom.m2." + key, arguments);
    private static string M3(string key, params object[] arguments) =>
        LanguageText.Get("serverroom.m3." + key, arguments);
    private static string CoinName(string id) => M3("coin." + id);

    private static GameObject Space(Transform parent, string name)
    {
        var go = UiElements.New(name, parent);
        var rect = UiElements.Rect(go);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
        rect.sizeDelta = new Vector2(Width, Height);
        rect.anchoredPosition = Vector2.zero;
        return go;
    }

    private static GameObject Box(Transform parent, string name, float x, float y, float w, float h, Color color, bool raycast = false)
    {
        var image = UiElements.Image(parent, name, color, raycast);
        UiElements.Place(image.gameObject, x, y, w, h);
        return image.gameObject;
    }

    private TextMeshProUGUI Label(Transform parent, string name, string text, float x, float y, float w, float h,
        float size, bool left = false, bool wrap = false)
    {
        var label = UiElements.Text(parent, name, text, font, size, left);
        // This new fixed-layout view has its own metrics; avoid the older panel enlargement.
        label.fontSize = size;
        label.enableWordWrapping = wrap;
        if (wrap) label.alignment = (TextAlignmentOptions)257;
        UiElements.Place(label.gameObject, x, y, w, h);
        allLabels.Add(label);
        return label;
    }

    private Action BindView(Action action)
    {
        var viewGeneration = generation;
        return context.Bind(() =>
        {
            if (viewGeneration != generation || !built || disposing) return;
            action();
        });
    }

    private GameObject Button(Transform parent, string name, float x, float y, float w, float h, Color color,
        bool panel, Action action)
    {
        Action click = BindView(() =>
        {
            if (!visible || !interactive) return;
            if (panel ? !panelState.IsOpen : panelState.BlocksInput) return;
            if (commandBusy) return;
            action();
        });
        var go = panel ? CreateBrowserButton(parent, name, color, click) : UiElements.Button(canvas, parent, name, color, click);
        UiElements.Place(go, x, y, w, h);
        var button = go.GetComponent<Button>();
        button.interactable = false;
        (panel ? panelButtons : sceneButtons).Add(button);
        return go;
    }

    internal void PrepareRoom()
    {
        if (sceneHover == null) DrawRoom();
        renderedRevision = null;
    }

    private void DrawRoom()
    {
        var parent = roomSpace.transform;
        roomBackground = UiElements.Image(parent, "ServerRoomBackground", Color.white, false);
        roomBackground.sprite = UiSurfaceAssets.Artwork("server_room_background");
        UiElements.Place(roomBackground.gameObject, 0, 0, Width, Height);
        sceneHover = new EntryOutlineView(roomBackground.sprite);
        var exit = Button(parent, "ReturnToWorkroom", 65, 150 + DoorShiftY, 195, 415, Color.clear, false, () =>
        {
            // Disable immediately; the owner commits the actual region change under black.
            interactive = false;
            SyncInteraction();
            returnToWorkroom?.Invoke();
        });
        AttachSceneHover(exit, ReturnDoorContour, () => Text("exit"));

        Box(parent, "ControlMonitorScreen", 374, 365 + DeskShiftY, 126, 73,
            new Color(.025f, .03f, .04f, 1));
        var computer = Button(parent, "ControlComputer", 325, 320 + DeskShiftY, 220, 160, Color.clear, false, OpenComputer);
        AttachSceneHover(computer, ControlMonitorContour, () => Text("computer"));

        DrawRack(parent, 650, 1);
        DrawRack(parent, 925, 6);
        // Later sibling wins over the control-computer hit rectangle at the desk's left edge.
        var speakerRect = new Rect(321, 456, 36, 44);
        var speaker = Button(parent, "AudioSpeaker", speakerRect.x, speakerRect.y, speakerRect.width, speakerRect.height,
            Color.clear, false, owner.AudioSettings.Open);
        var speakerArt = UiElements.Image(speaker.transform, "SpeakerArt", Color.white, false);
        speakerArt.sprite = UiSurfaceAssets.Artwork("server_room_audio_speaker");
        UiElements.Stretch(speakerArt.gameObject);
        sceneHover.AddRoomSprite(speaker, speakerArt.sprite, speakerRect, parent, null, () => LanguageText.Get("audio.speaker_hint"));
        DrawJiangbaiResident();
    }

    private void DrawRack(Transform parent, float x, int firstSlot)
    {
        for (var row = 0; row < 5; row++)
        {
            var slot = firstSlot + row;
            var y = 168 + RackShiftY + row * 86;
            var machine = UiElements.Image(parent, "SlotMachine" + slot, Color.white, false);
            UiElements.Place(machine.gameObject, x + 18, y, 209, 68);
            machine.preserveAspect = true;
            machine.enabled = false;
            rackMachines.Add(machine);
            // Keep the complete 209x68 machine face clear. The existing 18px
            // inter-slot gap holds all dynamic labels and the status indicator.
            Box(parent, "SlotInfo" + slot, x + 18, y + 68, 209, 18, new Color(.08f, .13f, .13f, 1));
            Box(parent, "SlotInfoHi" + slot, x + 18, y + 68, 209, 1, new Color(.29f, .34f, .29f, .5f));
            var lamp = Box(parent, "SlotLamp" + slot, x + 213, y + 72, 10, 10, ServerRoomStatusArt.ColorFor(ServerRoomStatusArt.State.Locked));
            rackLamps.Add(lamp.GetComponent<Image>());
            rackHoverDetails.Add(Text("locked"));
            var caption = Label(parent, "SlotCaption" + slot, Text("slot_caption"), x + 22, y + 68, 24, 18, 9, true);
            caption.fontStyle = FontStyles.Normal; caption.color = new Color(.478f,.522f,.451f,1);
            var number = Label(parent, "SlotNumber" + slot, slot.ToString("00"), x + 44, y + 68, 36, 18, 12, true);
            number.color = new Color(.933f,.918f,.867f,1);
            var status = Label(parent, "SlotStatus" + slot, Text("locked"), x + 86, y + 68, 121, 18, 11, true);
            status.fontStyle = FontStyles.Normal; status.alignment = TextAlignmentOptions.MidlineRight;
            rackLabels.Add(status);
            var slotButton = Button(parent, "SlotPreview" + slot, x + 18, y, 209, 68, Color.clear, false, () => OpenSlot(slot));
            AttachSlotHover(slotButton, x + 18, y, slot);
        }
    }

    private void DrawPanel() => DrawBrowserPanel();

    internal bool LaptopVisible { get; private set; }

    private const int LaptopOrder = 32720;

    private void OpenComputer() => OpenDesktop(false);

    internal bool OpenDesktop(bool laptop)
    {
        if (!panelState.Open(true)) return false;
        if (laptop)
        {
            LaptopVisible = true;
            canvas.sortingOrder = LaptopOrder;
            roomSpace.SetActive(false);
            backdrop.gameObject.SetActive(false);
        }
        ClearSelection();
        panelTitle.text = Text("computer_title");
        browserNavigation.Reset(); mode = PanelMode.Computer; selectedPage = 0; selectedRack = -1;
        browserMinimized = true;
        // The driver renders a laptop later in this same tick.
        if (!laptop)
        {
            RefreshContent();
            SyncInteraction();
        }
        return true;
    }

    private void SetPage(int page)
    {
        if (!panelState.IsOpen || page < 0 || page >= Pages.Length) return;
        var target = page switch {
            1 => ServerRoomBrowserNavigation.Page.Mining,
            2 => ServerRoomBrowserNavigation.Page.Trading,
            3 => ServerRoomBrowserNavigation.Page.Operation,
            _ => ServerRoomBrowserNavigation.Page.Overview
        };
        NavigateBrowser(new ServerRoomBrowserNavigation.Route(target, page == 2 ? selectedCoin : 0));
    }

    private void OpenSlot(int slot)
    {
        if (slot < 1 || slot > 10) return;
        if (!panelState.IsOpen)
        {
            if (!panelState.Open(true)) return;
            ClearSelection(); browserNavigation.Reset();
        }
        NavigateBrowser(new ServerRoomBrowserNavigation.Route(ServerRoomBrowserNavigation.Page.Rack, slot - 1));
    }

    private ActionWidget Widget(Transform parent, string name, float x, float y, float w, float h)
    {
        var widget = new ActionWidget();
        widget.Root = Button(parent, name, x, y, w, h, ServerRoomBrowserTheme.ColorFor(WebPaper), true,
            () => { if (widget.Allowed) widget.Action?.Invoke(); });
        widget.Control = widget.Root.GetComponent<Button>();
        widget.Label = WebLabel(widget.Root.transform, "Label", "", 4, 0, w - 8, h, h < 36 ? 14 : 16, false);
        widgets.Add(widget);
        return widget;
    }

    private static int ClampPage(int page, int count) => Math.Clamp(page, 0, Math.Max(0, (count - 1) / PageSize));
    private static bool Movable(ServerRoomState.Document current, int rack) =>
        current.Racks.FirstOrDefault(entry => entry.RackIndex == rack) is { } entry &&
        ServerRoomRackRules.Move(true, entry.PoweredOn, current.Leases.Any(lease => lease.RecordId == entry.RecordId)) ==
            ServerRoomRackRules.Refusal.None;
    private static string MachineName(ServerRoomMachine.Definition definition) =>
        definition.Model.DoctorBody ? ServerRoomHardware.Name(definition) : M2("machine_name", M2(definition.Kind), definition.Tier);
    private static string Display(WorkroomItemCodec.Snapshot item) => string.IsNullOrWhiteSpace(item.DisplayName) ? item.Identifier : item.DisplayName;
    private static string Number(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private void Bind(ActionWidget widget, string text, bool allowed, Action action, bool show = true)
    {
        if (widget.Allowed != allowed || !widget.Bound) appliedInteraction = null;
        widget.Action = action; widget.Allowed = allowed; widget.Bound = true;
        widget.Label.text = text;
        StyleWidget(widget, widget.Background, widget.Ink);
        widget.Root.SetActive(show);
    }

    private void Execute(Func<bool> action) => Execute(() => RequireApplied(action()));
    private void RequireApplied(bool applied)
    {
        if (!applied) throw owner.ServerRoom.LastFailure ?? new InvalidOperationException(M3("not_ready"));
    }

    private void Execute(Action action)
    {
        if (commandBusy || lastCommandFrame == Time.frameCount) return;
        CloseBrowserMenus();
        if (!owner.ServerRoom.Ready)
        {
            Present(null, new InvalidOperationException(M2("unavailable")));
            return;
        }
        lastCommandFrame = Time.frameCount; commandBusy = true;
        ServerRoomState.Document before;
        long? beforeRevision;
        long? beforeOrders;
        long beforeStorage;
        int beforeCount;
        Exception refusal = null;
        try
        {
            // Commands finish synchronously; the guard blocks reentry without
            // toggling every unrelated Selectable through its disabled tint.
            before = owner.ServerRoom.Current; beforeRevision = before?.Revision;
            beforeOrders = owner.ServerOrders.CurrentRevision;
            beforeStorage = owner.Storage.State.Revision;
            beforeCount = owner.Storage.State.Items.Count;
        }
        catch (Exception displayFailure)
        {
            commandBusy = false;
            owner.FaultUi(displayFailure, "serverroom-command-controls");
            return;
        }
        try { action(); }
        catch (Exception failure) { refusal = failure; }
        finally { commandBusy = false; renderedRevision = null; }
        if (!context.IsCurrent || disposing) return; // The command can cross native callbacks.
        // Neither audio nor drawing can change the completed action's outcome.
        Present(() =>
        {
            var after = owner.ServerRoom.Current;
            if (owner.ServerRoom.AssetPending ||
                after?.Revision == beforeRevision && owner.ServerOrders.CurrentRevision == beforeOrders &&
                owner.Storage.State.Revision == beforeStorage) return null;
            string cue = owner.ServerOrders.CurrentRevision != beforeOrders ? null : "confirm";
            if (before != null && after != null)
            {
                if (after.Racks.Count > before.Racks.Count) cue = "metal_drop";
                else if (after.Racks.Count < before.Racks.Count) cue = "metal_drag";
                else if (after.Leases.Count > before.Leases.Count) cue = "lease_notice";
                else if (after.Racks.Count(r => r.PoweredOn) > before.Racks.Count(r => r.PoweredOn)) cue = "machine_start";
                else if (after.Racks.Count(r => r.PoweredOn) < before.Racks.Count(r => r.PoweredOn)) cue = "machine_stop";
                else if (owner.Storage.State.Revision != beforeStorage)
                    cue = owner.Storage.State.Items.Count > beforeCount ? "remove" : "insert";
            }
            return cue;
        }, refusal);
    }

    private void Present(Func<string> successCue, Exception refusal)
    {
        try
        {
            if (refusal == null)
            {
                notice = M2("success"); noticeIsError = false;
                var cue = successCue?.Invoke();
                if (cue != null) owner.RoomAudio.Play(cue);
            }
            else { ShowError(refusal); owner.RoomAudio.Play("warning"); }
            // A completed command invalidates the scene and its open panel together.
            if (built && visible && !renderedRevision.HasValue) RefreshIfChanged();
            else RefreshContent();
            SyncInteraction();
        }
        catch (Exception displayFailure) { owner.FaultUi(displayFailure, "serverroom-feedback"); }
    }

    private void SuspendRead()
    {
        // Failed admission must not become a successful repaint cache entry.
        // The existing visible-frame refresh can resume when the original work ends.
        renderedRevision = null;
        appliedInteraction = null;
        foreach (var widget in widgets) { widget.Allowed = false; widget.Action = null; }
        CloseBrowserMenus();
        notice = M3("not_ready"); noticeIsError = false;
        RefreshBrowserShell(owner.ServerRoom.Current, true);
        RefreshConfirmation();
        if (confirmation != null) confirmAccept.Allowed = false;
        noticeLabel.text = notice;
        SetBrowserTone(noticeLabel, WebMuted);
    }

    private void ShowError(Exception exception)
    {
        notice = M2("error", exception.Message);
        noticeIsError = true;
        if (UiElements.Alive(noticeLabel))
        { noticeLabel.text = notice; SetBrowserTone(noticeLabel, BrowserTone.Error); }
    }

    private void ClearFocus()
    {
        ClearHardcoreFocus();
        if (UiElements.Alive(quantity) && quantity.isFocused)
        { keyboardOwned = true; inputNeutralFrames = 0; quantity.DeactivateInputField(); }
        var events = EventSystem.current;
        if (!UiElements.Alive(events) || events.currentSelectedGameObject == null ||
            !UiElements.Alive(canvas)) return;
        for (var current = events.currentSelectedGameObject.transform; current != null; current = current.parent)
            if (ReferenceEquals(current, canvas.transform)) { events.SetSelectedGameObject(null); return; }
    }

    private void ClearSelection()
    {
        // Closing a window is not a command to discard a draft or pending order.
        ClearFocus(); CloseBrowserMenus();
        renderedRevision = null;
    }

    private void RefreshIfChanged()
    {
        var previousFacts = repaintFacts;
        try
        {
            var current = owner.ServerRoom.Current;
            var ready = owner.ServerRoom.Ready && current != null;
            var revision = (current?.Revision, owner.Storage.State.Revision, ready, owner.ServerRoom.Error,
                owner.ServerOrders.CurrentRevision, owner.ProductionSupplies.CurrentOrders?.Revision,
                owner.ProductionSupplies.Error, selectedOrderId, Cash(), Today(), owner.ServerRoom.AllowCommands,
                owner.LuoxiStory.Unlocked);
            if (revision == renderedRevision) return;
            renderedRevision = revision;
            if (LaptopVisible)
            {
                if (panelState.IsOpen) RefreshContent();
                return;
            }
            var unlocked = ready ? ServerRoomState.UnlockedSlots(current) : 0;
            repaintFacts = ready ? new ServerRoomViewFacts(owner.ServerRoom, current) : null;
            var facts = repaintFacts?.ById;
            var forecast = repaintFacts?.Forecast;
            if (ready && forecast == null) { SuspendRead(); return; }
            for (var rack = 0; rack < rackLabels.Count; rack++)
            {
                var entry = ready ? current.Racks.FirstOrDefault(item => item.RackIndex == rack) : null;
                var lease = entry == null ? null : current.Leases.FirstOrDefault(item => item.RecordId == entry.RecordId);
                var fact = entry == null ? null : facts[entry.RecordId];
                var unpaid = entry != null && forecast.Unpaid.Contains(entry.RecordId);
                var state = RackVisualState(rack >= unlocked, entry, lease != null, fact, forecast);
                RefreshRackArtwork(rack, rack < unlocked ? entry : null);
                var status = rack >= unlocked ? Text("locked") : entry == null ? Text("empty") :
                    lease != null ? M3("leased") : !fact.CanRun ? M3("cannot_run") :
                    !entry.PoweredOn ? M3("manual_stop") : PlanReason(forecast, entry.RecordId);
                rackLabels[rack].text = status;
                rackLabels[rack].color = ServerRoomStatusArt.ColorFor(state);
                rackHoverDetails[rack] = entry == null || rack >= unlocked ? status :
                    M2(entry.Kind) + " · " + (lease != null ? M3("lease_locked", lease.RemainingDays, lease.DueDay) :
                    unpaid ? M3("on") + " · " + M3("unpaid") : status);
                rackLamps[rack].sprite = ServerRoomStatusArt.SpriteFor(state);
                rackLamps[rack].color = ServerRoomStatusArt.ColorFor(state);
            }
            if (panelState.IsOpen) RefreshContent();
        }
        finally { repaintFacts = previousFacts; }
    }

    private static ServerRoomStatusArt.State RackVisualState(bool locked, ServerRoomState.RackReference entry,
        bool leased, ServerRoomEconomy.MachineFact fact, Forecast forecast)
    {
        return (ServerRoomStatusArt.State)ServerRoomDisplay.RackStatus(locked, entry != null, leased,
            entry?.PoweredOn == true, fact?.CanRun == true,
            forecast != null && entry != null && !forecast.Stopped.Contains(entry.RecordId));
    }

    private void RefreshRackArtwork(int rack, ServerRoomState.RackReference entry)
    {
        var image = rackMachines[rack];
        image.enabled = false;
        image.sprite = null;
        if (entry == null) return;
        var record = owner.Storage.State.FindRack(rack);
        if (record == null || record.Id != entry.RecordId || record.Item.Nodes.Count == 0 ||
            record.Item.Nodes[0].UniqueId != entry.UniqueId ||
            !ServerRoomMachine.TryDefinition(record.Item.Identifier, out var definition) || definition.Kind != entry.Kind)
            throw new InvalidOperationException(M2("unavailable", ""));
        image.sprite = UiSurfaceAssets.Artwork(ServerRoomHardware.ArtworkName(definition, rack: true));
        image.enabled = true;
    }

    private void RefreshContent()
    {
        if (!built || disposing || !panelState.IsOpen) return;
        if (browserMinimized)
        {
            confirmShield.SetActive(false);
            RefreshBrowserShell(owner.ServerRoom.Current, navigationOnly: true);
            appliedInteraction = null;
            return;
        }
        if (!owner.ServerRoom.CanRead) { SuspendRead(); return; }
        var previousFacts = repaintFacts;
        try
        {
            appliedInteraction = null;
            // Rebind in place. Hide only controls omitted by the resulting page.
            foreach (var widget in widgets) { widget.Bound = false; widget.Allowed = false; widget.Action = null; }
            foreach (var label in sourceTexts.Concat(installedTexts)) { label.text = ""; label.gameObject.SetActive(false); }
            sourceHeading.text = installedHeading.text = sourcePageLabel.text = installedPageLabel.text = "";
            actions.SetActive(false); lists.SetActive(false); slotDiagram.SetActive(false);
            tabs.SetActive(true);
            var m3 = mode == PanelMode.Computer && owner.ServerRoom.Ready && owner.ServerRoom.Current?.Enabled == true;
            m3Content.SetActive(m3); panelBody.gameObject.SetActive(!m3 && mode != PanelMode.Catalog && mode != PanelMode.Production);
            overviewPage.SetActive(m3 && selectedPage == 0); miningPage.SetActive(m3 && selectedPage == 1);
            tradingPage.SetActive(m3 && selectedPage == 2); operationPage.SetActive(m3 && selectedPage == 3);
            var current = owner.ServerRoom.Current;
            if (owner.ServerRoom.Ready && current != null)
                repaintFacts = previousFacts != null && ReferenceEquals(previousFacts.Document, current)
                    ? previousFacts : new ServerRoomViewFacts(owner.ServerRoom, current);
            InitializeDraft(current);
            if (mode == PanelMode.Production) RefreshProductionBrowser(ProductionPageNumber);
            else if (!owner.ServerRoom.Ready || current == null)
                panelBody.text = M2("unavailable", owner.ServerRoom.Error ?? "");
            else if (mode == PanelMode.Computer) RefreshComputer(current);
            else if (mode == PanelMode.Catalog) RefreshCatalog(current);
            else RefreshRack(current);
            RefreshHardcore(current);
            RefreshConfirmation();
            RefreshBrowserShell(current);
            foreach (var widget in widgets) if (!widget.Bound) widget.Root.SetActive(false);
            noticeLabel.text = notice != "" ? notice : owner.ServerRoom.Ready && current != null ? Web("ready") : M3("not_ready");
            SetBrowserTone(noticeLabel, noticeIsError ? BrowserTone.Error : WebMuted);
            // Source models and error strings can introduce characters absent from
            // the static controls; prepare the actual displayed text as well.
            UiFonts.Require((Text("title")) + (string.Join("", allLabels.Select(label => label.text))));
        }
        finally { repaintFacts = previousFacts; }
    }

    private void RefreshComputer(ServerRoomState.Document current)
    {
        panelTitle.text = Text("computer_title");
        if (current.Enabled)
        {
            if (hardcorePage != HardcorePage.None) return;
            if (selectedPage == 0) RefreshOverview(current);
            else if (selectedPage == 1) RefreshMining(current);
            else if (selectedPage == 2) RefreshTrading(current);
            else RefreshOperation(current);
            return;
        }
        panelBody.text = M2("disabled_body", ServerRoomState.EnableCost);
        actions.SetActive(true);
        Bind(primaryAction, M2("enable", ServerRoomState.EnableCost), Cash() >= ServerRoomState.EnableCost,
            () => Execute(owner.ServerRoom.Enable));
        StyleWidget(primaryAction, WebBlue, BrowserTone.OnAccent);
        slotStatus.text = Web("available_cash") + "：" + Web("cash_unit", Cash());
    }

    private static int Cash() => PlayerStore.IsInstanceExist() && PlayerStore.Instance != null ? PlayerStore.Instance.GetCash() : 0;
    private static int Today() => StoreStation.Instance != null ? StoreStation.GetDayCounter() : -1;
    private ServerRoomViewFacts repaintFacts;
    private ServerRoomViewFacts ViewFacts(ServerRoomState.Document current) =>
        repaintFacts != null && ReferenceEquals(repaintFacts.Document, current)
            ? repaintFacts : new ServerRoomViewFacts(owner.ServerRoom, current);

    private void RefreshOverview(ServerRoomState.Document current)
    {
        var machines = ViewFacts(current).Machines;
        var forecast = ViewFacts(current).Forecast;
        if (forecast == null) { SuspendRead(); return; }
        RefreshBrowserOverview(current, forecast);
        var facts = ViewFacts(current).ById;
        for (var i = 0; i < 10; i++)
        {
            var rack = i; var reference = current.Racks.FirstOrDefault(item => item.RackIndex == rack);
            string text;
            if (i >= ServerRoomState.UnlockedSlots(current)) text = M3("locked_card", i + 1);
            else if (reference == null) text = M3("empty_card", i + 1);
            else
            {
                var fact = facts[reference.RecordId];
                var lease = current.Leases.FirstOrDefault(item => item.RecordId == reference.RecordId);
                var status = lease != null ? M3("lease_locked", lease.RemainingDays, lease.DueDay) : !fact.CanRun ? M3("cannot_run") :
                    !reference.PoweredOn ? M3("manual_stop") : forecast.Unpaid.Contains(reference.RecordId) ? M3("unpaid") : forecast.Stopped.Contains(reference.RecordId) ? M3("cannot_run") : M3("running");
                text = M3("overview_card", i + 1, M2(reference.Kind), status, Number(fact.EffectiveCompute), fact.DailyFee,
                    reference.Kind == "mining" ? CoinName(reference.CoinId) : "");
            }
            var unlocked = ServerRoomState.UnlockedSlots(current);
            Bind(overviewCards[i], text, i <= unlocked, i == unlocked ? () => SetPage(3) : () => OpenSlot(rack + 1), i <= unlocked);
            RefreshBrowserOverviewRow(i, current, reference, reference == null ? null : facts[reference.RecordId], forecast);
        }
    }
    private void RefreshMining(ServerRoomState.Document current)
    {
        var machines = ViewFacts(current).Machines;
        var forecast = ViewFacts(current).Forecast;
        if (forecast == null) { SuspendRead(); return; }
        miningSummary.text = M3("mining_summary", forecast.Demand, forecast.Payable, Cash(), forecast.Unpaid.Count);
        var facts = ViewFacts(current).ById;
        var miners = current.Racks.Where(item => item.Kind == "mining").OrderBy(item => item.Priority).ThenBy(item => item.RackIndex).ToArray();
        foreach (var label in minerTexts) label.gameObject.SetActive(false);
        foreach (var label in minerStates) label.text = "";
        minerPage = ClampPage(minerPage, miners.Length);
        for (var i = 0; i < 5; i++)
        {
            var index = minerPage * 5 + i;
            if (index >= miners.Length) continue;
            var rack = miners[index]; var fact = facts[rack.RecordId];
            var status = !rack.PoweredOn ? M3("manual_stop") : PlanReason(forecast, rack.RecordId);
            minerTexts[i].gameObject.SetActive(true);
            minerTexts[i].text = H("ui_miner_identity", rack.RackIndex + 1, fact.Tier, ModeName(rack.Mode), Number(ServerRoomEconomy.Health(current, rack.UniqueId)), rack.Priority + 1);
            minerStates[i].text = status;
            SetBrowserTone(minerStates[i], rack.PoweredOn && forecast.Plan.Machines.Any(m => m.RecordId == rack.RecordId && m.Runs) ? BrowserTone.Gain : BrowserTone.Loss);
            Bind(minerPower[i], rack.PoweredOn ? M3("stop") : M3("run"), rack.PoweredOn || fact.CanRun,
                () => Execute(() => owner.ServerRoom.Power(rack.RecordId, !rack.PoweredOn)));
            var row = i;
            Bind(minerCoin[i], CoinName(rack.CoinId), true, () => OpenBrowserCoinMenu(rack.RecordId, row));
            Bind(minerUp[i], "↑", rack.Priority > 0, () => Execute(() => owner.ServerRoom.Priority(rack.RecordId, rack.Priority - 1)));
            Bind(minerDown[i], "↓", rack.Priority < 9, () => Execute(() => owner.ServerRoom.Priority(rack.RecordId, rack.Priority + 1)));
            Bind(minerConfigure[i], H("machine"), true, () => OpenMachine(rack.RecordId));
            StyleSwitch(minerPower[i], rack.PoweredOn);
            StyleWidget(minerCoin[i]); StyleWidget(minerUp[i]); StyleWidget(minerDown[i]); StyleWidget(minerConfigure[i], WebPaper, WebBlue);
        }
        if (miners.Length == 0) miningSummary.text += "\n" + M3("mining_empty");
        miningPager.text = M2("page", minerPage + 1, Math.Max(1, (miners.Length + 4) / 5));
        Bind(miningPrevious, M2("previous"), minerPage > 0, () => { CloseBrowserMenus(); minerPage--; RefreshContent(); SyncInteraction(); });
        Bind(miningNext, M2("next"), (minerPage + 1) * 5 < miners.Length, () => { CloseBrowserMenus(); minerPage++; RefreshContent(); SyncInteraction(); });
        var gains = Enumerable.Range(0, 5).Where(i => forecast.Produced[i] > 0)
            .Select(i => CoinName(ServerRoomState.CoinIds[i]) + "+" + PriceNumber(forecast.Produced[i]));
        miningOutput.text = M3("mining_output", string.Join(" / ", gains));
    }
    private bool TradingReady(ServerRoomState.Document current) => owner.ServerRoom.CanTradeToday(current);
    private void RefreshTrading(ServerRoomState.Document current)
    {
        selectedCoin = Math.Clamp(selectedCoin, 0, 4);
        for (var i = 0; i < 5; i++)
        {
            var coin = i;
            Bind(coinTabs[i], CoinName(ServerRoomState.CoinIds[i]), true, () =>
            { NavigateBrowser(new ServerRoomBrowserNavigation.Route(ServerRoomBrowserNavigation.Page.Trading, coin)); });
            coinTabs[i].Label.text = CoinName(ServerRoomState.CoinIds[i]) + "\n" +
                (current.Market.Initialized ? Web("cash_unit", PriceNumber(current.Market.Prices[i])) : "—");
            StyleWidget(coinTabs[i], i == selectedCoin ? WebSelected : WebPaper, i == selectedCoin ? WebBlue : WebInk);
        }
        var ready = TradingReady(current); var wallet = current.Coins[selectedCoin];
        var price = owner.ServerRoom.Display.Wallets[selectedCoin].Price;
        var average = AveragePrice(wallet.Cost, wallet.MicroUnits);
        tradingHint.text = ready ? H("trade_hint") : M3("not_ready");
        quantity.interactable = ready;
        Bind(tradeBuy, M3("buy"), ready, () => PreviewTrade(true, false));
        Bind(tradeSell, M3("sell"), ready && wallet.MicroUnits > 0, () => PreviewTrade(false, false));
        Bind(tradeAll, M3("sell_all", Quantity(wallet.MicroUnits)), ready && wallet.MicroUnits > 0, () => PreviewTrade(false, true));
        RefreshBrowserWallet(current, wallet, price, average);
        DrawHistory(current.Market);
        RefreshChartMarkers(current);
    }
    private void DrawHistory(ServerRoomState.MarketState market)
    {
        foreach (var segment in chartLines) segment.SetActive(false);
        if (!market.Initialized || market.History.Count == 0)
        { chartHigh.text = chartLow.text = ""; chartDays.text = M3("not_ready"); return; }
        var points = ServerRoomChartModel.Points(market.History.Select(day =>
            new ServerRoomChartModel.DayPrice(day.Day, day.Prices[selectedCoin])).ToArray());
        var prices = points.Select(point => point.Price).ToArray();
        var min = prices.Min(); var max = prices.Max();
        chartHigh.text = PriceNumber(max); chartLow.text = PriceNumber(min);
        chartDays.text = M3("history_days", points[0].Day, points[^1].Day, ServerRoomChartModel.CalendarDays(points[0].Day, points[^1].Day));
        if (prices.Length == 1)
        {
            UiElements.Place(chartLines[0], 82, 113, 542, 2);
            SetBrowserTone(chartLines[0].GetComponent<Image>(), BrowserTone.ChartLine);
            UiElements.Rect(chartLines[0]).localEulerAngles = Vector3.zero;
            chartLines[0].SetActive(true); return;
        }
        for (var i = 0; i < prices.Length - 1; i++)
        {
            var x = points[i].X; var nextX = points[i + 1].X;
            var y = points[i].Y; var nextY = points[i + 1].Y;
            var dx = nextX - x; var dy = nextY - y;
            var direction = points[i + 1].Direction;
            SetBrowserTone(chartLines[i].GetComponent<Image>(), direction > 0 ? BrowserTone.ChartRise : direction < 0 ? BrowserTone.ChartFall : BrowserTone.ChartLine);
            UiElements.Place(chartLines[i], x, y, MathF.Sqrt(dx * dx + dy * dy), 2);
            UiElements.Rect(chartLines[i]).localEulerAngles = new Vector3(0, 0, -MathF.Atan2(dy, dx) * 180 / MathF.PI);
            chartLines[i].SetActive(true);
        }
    }
    private void PreviewTrade(bool buy, bool all)
    {
        var current = owner.ServerRoom.Current ?? throw new InvalidOperationException(M3("not_ready"));
        var id = ServerRoomState.CoinIds[selectedCoin];
        long units;
        if (all) units = current.Coins[selectedCoin].MicroUnits;
        else if (!ReadTradeInput(out units, out var inputError))
        { Present(null, new InvalidOperationException(inputError)); return; }
        if (!owner.ServerRoom.TryMaximumTrade(id, buy, out var maximum)) { SuspendRead(); return; }
        if (units > maximum) { ShowTradeLimit(buy, maximum); return; }
        if (!owner.ServerRoom.TryTradeQuote(id, units, buy, out var quote)) { SuspendRead(); return; }
        if (quote.CashDelta == 0) { Present(null, new InvalidOperationException(LanguageText.Get("serverroom.trade.minimum_proceeds"))); return; }
        var day = current.Market.QuoteDay.Value; var price = quote.Price;
        var cashBefore = Cash();
        var summary = H("trade_summary", buy ? M3("buy") : M3("sell"), CoinName(id), Quantity(units),
            H(buy ? "trade_payment" : "trade_receipt"), Math.Abs(quote.CashDelta), checked(cashBefore + quote.CashDelta));
        if (buy && quote.Value + quote.Fee < 1m)
            summary += "\n\n" + H("trade_small_order", Math.Abs(quote.CashDelta));
        var details = H("trade_terms", buy ? M3("buy") : M3("sell"), CoinName(id), day,
            PriceNumber(price), Quantity(units), PriceNumber(quote.Value), PriceNumber(quote.Fee),
            Math.Abs(quote.CashDelta), cashBefore, PriceNumber(quote.Value / quote.Quantity),
            PriceNumber(Math.Abs(quote.CashDelta) / quote.Quantity), quote.FeeRate * 100m);
        ShowConfirmation(summary,
            () => owner.ServerRoom.TradeConfirmed(id, units, buy, day, price, quote.Revision, quote.NetBefore,
                quote.CollectionRevision, quote.Benefits, quote.FeeRate),
            details, H(buy ? "trade_confirm_buy" : "trade_confirm_sell"));
    }
    private void RefreshOperation(ServerRoomState.Document current)
    {
        var display = owner.ServerRoom.Display;
        operationSummary.text = M3("operation_summary", display.UnlockedSlots, display.HighestTier, Cash());
        var stage = ServerRoomState.CompletedStages(current);
        var forecast = ViewFacts(current).Forecast;
        if (forecast == null) { SuspendRead(); return; }
        RefreshUpgradeCard(current, true, operationPower, powerCapacity, powerNext, powerLoad, forecast.Plan.DeviceWatts * 1.15m);
        RefreshUpgradeCard(current, false, operationCooling, coolingCapacity, coolingNext, coolingLoad, forecast.Plan.DeviceWatts);
        operationUpgrade.text = stage < current.Upgrades.Count
            ? M3("upgrade", stage + 1, current.Upgrades[stage].Power ? M2("paid") : "—", current.Upgrades[stage].Cooling ? M2("paid") : "—")
            : M2("full_upgrade");
        Bind(operationCatalog, M2("catalog"), true, OpenBrowserCatalog);
        var servers = current.Racks.Where(rack => rack.Kind == "server").OrderBy(rack => rack.RackIndex).ToArray();
        if (servers.All(rack => rack.RecordId != selectedServer)) selectedServer = servers.FirstOrDefault()?.RecordId ?? "";
        leasePage = ClampPage(leasePage, servers.Length);
        for (var i = 0; i < 5; i++)
        {
            var index = leasePage * 5 + i;
            if (index >= servers.Length) continue;
            var rack = servers[index]; var fact = ViewFacts(current).ById[rack.RecordId];
            var lease = current.Leases.FirstOrDefault(item => item.RecordId == rack.RecordId);
            var dailyFee = lease?.DailyFee ?? ServerRoomMiningModel.ElectricityCost(fact.Watts, current.Network.ElectricityFactor);
            Bind(leaseRows[i], M3("lease_row", rack.RecordId == selectedServer ? "▶" : "", rack.RackIndex + 1,
                Number(fact.EffectiveCompute), dailyFee, lease != null ? M3("lease_locked", lease.RemainingDays, lease.DueDay) :
                    fact.CanRun ? M3("stopped") : M3("cannot_run")), true,
                () => { selectedServer = rack.RecordId; RefreshContent(); SyncInteraction(); });
            StyleWidget(leaseRows[i], rack.RecordId == selectedServer ? WebSelected : WebPaper);
        }
        operationPager.text = M2("page", leasePage + 1, Math.Max(1, (servers.Length + 4) / 5));
        Bind(operationPrevious, M2("previous"), leasePage > 0, () => { leasePage--; RefreshContent(); SyncInteraction(); });
        Bind(operationNext, M2("next"), (leasePage + 1) * 5 < servers.Length, () => { leasePage++; RefreshContent(); SyncInteraction(); });
        var selected = servers.FirstOrDefault(rack => rack.RecordId == selectedServer);
        operationLease.text = selected == null ? M3("lease_empty") : M3("lease_choose", selected.RackIndex + 1);
        RefreshLeaseButton(current, selected, leaseThree, 3);
        RefreshLeaseButton(current, selected, leaseFive, 5);
        RefreshLeaseButton(current, selected, leaseSeven, 7);
        StyleWidget(leaseThree, WebSelected, WebBlue); StyleWidget(leaseFive, WebSelected, WebBlue); StyleWidget(leaseSeven, WebSelected, WebBlue);
    }
    private void RefreshUpgradeCard(ServerRoomState.Document current, bool power, ActionWidget buy,
        TextMeshProUGUI capacity, TextMeshProUGUI nextLabel, Image fill, decimal load)
    {
        var title = H(power ? "ui_power" : "ui_cooling");
        var limit = power ? ServerRoomEconomy.PowerLimit(current, owner.ServerRoom.Benefits) : ServerRoomEconomy.HeatLimit(current, owner.ServerRoom.Benefits);
        capacity.text = H("ui_capacity", title, Number(load), limit);
        UiElements.Place(fill.gameObject, 12, 35, Math.Max(1, 434 * (float)Math.Clamp(limit <= 0 ? 0 : load / limit, 0, 1)), 8);
        var stage = ServerRoomState.CompletedStages(current);
        var paid = stage >= current.Upgrades.Count || (power ? current.Upgrades[stage].Power : current.Upgrades[stage].Cooling);
        if (paid)
        {
            nextLabel.text = stage >= current.Upgrades.Count ? M2("full_upgrade") : M2("paid");
            Bind(buy, nextLabel.text, false, null);
        }
        else
        {
            // Read the validated preview; the UI does not duplicate upgrade pricing or capacity rules.
            var change = ServerRoomState.PrepareUpgrade(current, power);
            var nextLimit = power ? ServerRoomEconomy.PowerLimit(change.Next, owner.ServerRoom.Benefits) : ServerRoomEconomy.HeatLimit(change.Next, owner.ServerRoom.Benefits);
            var price = -change.CashDelta;
            nextLabel.text = H("ui_capacity_next", nextLimit, price);
            Bind(buy, H("ui_upgrade"), Cash() >= price, () => ShowConfirmation(
                H("ui_upgrade_terms", title, limit, nextLimit, price, Cash()), () => owner.ServerRoom.Upgrade(power), acceptLabel: H("ui_upgrade_confirm"), brown: true));
        }
        StyleWidget(buy, WebBrown, BrowserTone.OnAccent);
    }

    private void RefreshLeaseButton(ServerRoomState.Document current, ServerRoomState.RackReference selected, ActionWidget widget, int days)
    {
        if (selected == null || current.Leases.Any(lease => lease.RecordId == selected.RecordId))
        { Bind(widget, M3("lease_button", days, "—"), false, null); return; }
        if (!owner.ServerRoom.TryLeaseQuote(selected.RecordId, days, out var quote, out _)) { SuspendRead(); return; }
        if (quote == null) { Bind(widget, M3("lease_button", days, "—"), false, null); return; }
        Bind(widget, M3("lease_button", days, quote.NetIncome), true, () =>
        {
            if (!owner.ServerRoom.TryLeaseQuote(selected.RecordId, days, out var fresh, out var reason)) { SuspendRead(); return; }
            if (fresh == null) { Present(null, new InvalidOperationException(reason)); return; }
            ShowConfirmation(M3("lease_terms", selected.RackIndex + 1, fresh.Days, Number(fresh.DailyRent),
                Number(fresh.Bonus * 100), Number(fresh.GrossRent), fresh.PrepaidFees, fresh.NetIncome, fresh.DueDay) +
                (fresh.CollectionMultiplier > 1m ? "\n" + LanguageText.Get("collection.lease.bonus") : ""),
                () => owner.ServerRoom.Lease(selected.RecordId, days));
        });
    }
    private void ShowConfirmation(string terms, Func<bool> action, string details = "", string acceptLabel = "", bool brown = false) =>
        ShowConfirmation(terms, () => RequireApplied(action()), details, acceptLabel, brown);

    private void ShowConfirmation(string terms, Action action, string details = "", string acceptLabel = "", bool brown = false)
    {
        HideChartMarkerTip();
        ClearFocus();
        var current = owner.ServerRoom.Current ?? throw new InvalidOperationException(M3("not_ready"));
        confirmationRun = current.Run; confirmationSlot = current.Slot; confirmationRevision = current.Revision;
        confirmationDay = Today(); confirmationCash = Cash();
        confirmationStorageEpoch = owner.Storage.State.Epoch; confirmationStorageRevision = owner.Storage.State.Revision;
        confirmation = action; confirmationSummary = terms; confirmationDetails = details;
        confirmationAcceptLabel = acceptLabel; confirmationExpanded = false; confirmationBrown = brown; confirmPage = 0;
        RefreshConfirmation(); SyncInteraction();
        UiFonts.Require((Text("title")) + (terms + details + acceptLabel + H("trade_details_show") + H("trade_details_hide") + M3("confirm") + M3("cancel")));
    }
    private bool ConfirmationCurrent()
    {
        var current = owner.ServerRoom.Current;
        return owner.ServerRoom.Ready && owner.ServerRoom.AllowCommands && current != null && current.Run == confirmationRun && current.Slot == confirmationSlot &&
            current.Revision == confirmationRevision && Today() == confirmationDay && Cash() == confirmationCash &&
            owner.Storage.State.Epoch == confirmationStorageEpoch && owner.Storage.State.Revision == confirmationStorageRevision;
    }
    private void RefreshConfirmation()
    {
        if (confirmation != null && !ConfirmationCurrent())
        { CancelConfirmation(); notice = M3("confirmation_expired"); noticeIsError = true; }
        confirmShield.SetActive(confirmation != null && !browserMinimized);
        if (confirmation == null)
        {
            confirmPager.text = "";
            return;
        }
        RefreshConfirmationLayout();
        Bind(confirmAccept, string.IsNullOrEmpty(confirmationAcceptLabel) ? M3("confirm") : confirmationAcceptLabel, true, () =>
        {
            if (!ConfirmationCurrent()) { CancelConfirmation(); ShowError(new InvalidOperationException(M3("confirmation_expired"))); SyncInteraction(); return; }
            var action = confirmation; CancelConfirmation(); Execute(action);
        });
        Bind(confirmCancel, M3("cancel"), true, () => { CancelConfirmation(); SyncInteraction(); });
        StyleWidget(confirmAccept, confirmationBrown ? WebBrown : WebBlue, BrowserTone.OnAccent); StyleWidget(confirmCancel);
    }
    private void RefreshConfirmationLayout()
    {
        var hasDetails = !string.IsNullOrEmpty(confirmationDetails);
        var expanded = hasDetails && confirmationExpanded;
        var width = expanded ? 820f : 580f;
        var height = expanded ? 530f : 420f;
        UiElements.Place(confirmFace, (BrowserWidth - width) / 2, expanded ? 18 : 74, width, height);
        var textHeight = expanded ? 280f : 190f;
        UiElements.Place(confirmText.gameObject, 24, 66, width - 48, textHeight);
        confirmText.fontSize = 17;
        // The only markup previously emitted here is the trusted bold summary wrapper.
        // Plain text preserves comparison signs and item names; measurement can split any page safely.
        confirmText.richText = false;
        var text = (confirmationSummary + (expanded ? "\n\n" + confirmationDetails : "")).Replace("<b>", "").Replace("</b>", "");
        var pages = BrowserTextPages(confirmText, text, width - 48, textHeight);
        confirmPage = Math.Clamp(confirmPage, 0, pages.Count - 1);
        confirmText.text = pages[confirmPage];
        var pagerY = 66 + textHeight + 8;
        UiElements.Place(confirmPrevious.Root, 24, pagerY, 80, 26);
        UiElements.Place(confirmNext.Root, width - 104, pagerY, 80, 26);
        UiElements.Place(confirmPager.gameObject, 112, pagerY, width - 224, 26);
        confirmPager.text = H("report_page", confirmPage + 1, pages.Count);
        Bind(confirmPrevious, M2("previous"), confirmPage > 0, () => { confirmPage--; RefreshConfirmationLayout(); SyncInteraction(); }, pages.Count > 1);
        Bind(confirmNext, M2("next"), confirmPage + 1 < pages.Count, () => { confirmPage++; RefreshConfirmationLayout(); SyncInteraction(); }, pages.Count > 1);
        StyleWidget(confirmPrevious); StyleWidget(confirmNext);
        UiElements.Place(confirmCancel.Root, width - 318, height - 62, 128, 38);
        UiElements.Place(confirmAccept.Root, width - 176, height - 62, 152, 38);
        UiElements.Place(confirmDetails.Root, 24, height - 106, width - 48, 32);
        UiElements.Place(confirmDetails.Label.gameObject, 4, 0, width - 56, 32);
        CompactWidget(confirmDetails); CompactWidget(confirmCancel); CompactWidget(confirmAccept);
        Bind(confirmDetails, H(expanded ? "trade_details_hide" : "trade_details_show"), hasDetails, () =>
        {
            if (!ConfirmationCurrent()) { RefreshConfirmation(); SyncInteraction(); return; }
            confirmationExpanded = !confirmationExpanded; confirmPage = 0;
            RefreshConfirmationLayout(); SyncInteraction();
        }, hasDetails);
        StyleWidget(confirmDetails, WebPaper, WebBlue);
    }
    private void CancelConfirmation()
    {
        confirmation = null;
        confirmationSummary = confirmationDetails = confirmationAcceptLabel = ""; confirmationExpanded = false; confirmationBrown = false; confirmPage = 0;
        if (confirmDetails != null && UiElements.Alive(confirmDetails.Root)) confirmDetails.Root.SetActive(false);
        if (UiElements.Alive(confirmShield)) confirmShield.SetActive(false);
    }

    private void RefreshCatalog(ServerRoomState.Document current) => RefreshBrowserCatalog(current);

    private void RefreshRack(ServerRoomState.Document current)
    {
        panelTitle.text = Text("slot_title", selectedRack + 1);
        rackState.text = "";
        Bind(backAction, M2("back"), true, () => ApplyBrowserRoute(browserNavigation.Back()));
        if (selectedRack < 0 || selectedRack >= ServerRoomState.UnlockedSlots(current))
        { panelBody.text = M2("locked_body"); rackState.text = Web("locked"); SetBrowserTone(rackState, WebMuted); return; }
        var reference = current.Racks.FirstOrDefault(entry => entry.RackIndex == selectedRack);
        lists.SetActive(true);
        if (reference == null)
        {
            panelBody.text = M2("no_machine");
            rackState.text = Web("empty"); SetBrowserTone(rackState, WebMuted);
            sourceHeading.text = M2("body_sources");
            FillSources(owner.ServerRoom.AvailableBodies(), true, null, true);
            return;
        }
        var record = owner.Storage.State.FindRack(selectedRack);
        if (record == null || record.Id != reference.RecordId || record.Item.Nodes[0].UniqueId != reference.UniqueId ||
            !ServerRoomMachine.TryDefinition(record.Item.Identifier, out var definition))
            throw new InvalidOperationException(M2("unavailable", ""));
        var info = record.Item.Nodes[0].Machine ?? new WorkroomMachineAssembly.MachineInfo
            { Version = 3, Kind = definition.Kind, Body = record.Item };
        var capacity = ServerRoomMachineFacts.Capacity(info);
        var movable = Movable(current, selectedRack);
        var editableParts = movable && ServerRoomMachine.PartsAvailable(info);
        var lease = current.Leases.FirstOrDefault(item => item.RecordId == reference.RecordId);
        panelBody.text = M3("rack_summary", MachineName(definition), info.Parts.Count, Number(capacity.BaseCompute),
            Number(capacity.EffectiveCompute), capacity.MemoryGB, capacity.RequiredMemoryGB, Number(capacity.Fraction * 100),
            capacity.DailyFee, lease != null ? M3("lease_locked", lease.RemainingDays, lease.DueDay) :
            reference.PoweredOn ? M3("running") : capacity.CanRun ? M3("manual_stop") : M3("cannot_run"));
        var rackDisplayStatus = lease != null ? M3("lease_locked", lease.RemainingDays, lease.DueDay) : !capacity.CanRun ? M3("cannot_run") : reference.PoweredOn ? M3("running") : M3("manual_stop");
        var rackDisplayTone = lease != null ? WebBrown : reference.PoweredOn && capacity.CanRun ? BrowserTone.Gain : BrowserTone.Loss;
        ServerRoomMiningModel.Capability miningCapacity = null;
        if (reference.Kind == ServerRoomMachine.Mining)
        {
            var facts = ViewFacts(current).Machines; var fact = facts.Single(f => f.RecordId == reference.RecordId);
            var forecast = ViewFacts(current).Forecast;
            if (forecast == null) { SuspendRead(); return; }
            var health = ServerRoomEconomy.Health(current, reference.UniqueId);
            var planned = forecast.Plan.Machines.FirstOrDefault(m => m.RecordId == reference.RecordId);
            rackDisplayStatus = reference.PoweredOn ? PlanReason(forecast, reference.RecordId) : M3("manual_stop");
            rackDisplayTone = planned?.Runs == true ? BrowserTone.Gain : BrowserTone.Loss;
            miningCapacity = ServerRoomMiningModel.Evaluate(fact.Tier, fact.Cards, ServerRoomMarket.CoinIndex(reference.CoinId), reference.Mode, health, current.Coins[ServerRoomMarket.CoinIndex(reference.CoinId)].Pool, owner.ServerRoom.Benefits, fact.DoctorBody);
            var shown = planned?.Runs == true ? planned.Capacity : miningCapacity;
            panelBody.text = H("parts_summary", MachineName(definition), CoinName(reference.CoinId), ModeName(reference.Mode),
                planned?.Runs == true ? ModeName(planned.Mode) : "—", Number(shown.EffectiveHash), Number(shown.Watts), Number(health),
                reference.PoweredOn ? PlanReason(forecast, reference.RecordId) : M3("manual_stop"));
        }
        rackState.text = rackDisplayStatus;
        SetBrowserTone(rackState, rackDisplayTone);
        slotDiagram.SetActive(true);
        Bind(takeAction, M2("take"), movable, () => Execute(() => owner.ServerRoom.TakeBody(selectedRack)));
        if (reference.Kind == "mining")
            Bind(rackPower, reference.PoweredOn ? M3("stop") : M3("run"), reference.PoweredOn || capacity.CanRun,
                () => Execute(() => owner.ServerRoom.Power(reference.RecordId, !reference.PoweredOn)));
        Bind(rackOperate, M3("manage"), true, () =>
        { if (reference.Kind == "mining") OpenMachine(reference.RecordId); else { selectedServer = reference.RecordId; SetPage(3); } });
        if (definition.Kind == ServerRoomMachine.Server)
        {
            Bind(cpuChoice, M2("cpu"), true, () => SetPartKind("cpu"));
            Bind(ramChoice, M2("ram"), true, () => SetPartKind("ram"));
            if (partKind is not ("cpu" or "ram")) partKind = "cpu";
            StyleWidget(cpuChoice, partKind == "cpu" ? WebSelected : WebPaper, partKind == "cpu" ? WebBlue : WebInk);
            StyleWidget(ramChoice, partKind == "ram" ? WebSelected : WebPaper, partKind == "ram" ? WebBlue : WebInk);
        }
        else partKind = "gpu";
        installedHeading.text = M2("installed"); sourceHeading.text = M2("part_sources", M2(partKind));
        var installed = info.Parts.OrderBy(part => part.Kind, StringComparer.Ordinal).ThenBy(part => part.Index).ToArray();
        var gpus = capacity.Gpus.ToList();
        installedPage = ClampPage(installedPage, installed.Length);
        for (var row = 0; row < PageSize; row++)
        {
            var index = installedPage * PageSize + row;
            if (index >= installed.Length) continue;
            var part = installed[index]; var label = installedTexts[row]; label.gameObject.SetActive(true);
            var gpuPosition = part.Kind == "gpu" ? gpus.FindIndex(card => card.Index == part.Index) : -1;
            var slotNumber = part.Index + 1;
            var name = Display(part.Item);
            if (gpuPosition < 0)
                label.text = M2("installed_row", M2(part.Kind), slotNumber, name, part.Item.Value);
            else
            {
                var gpu = gpus[gpuPosition];
                if (ComponentCatalog.Find(gpu.Identifier) is { } catalogGpu) name = ComponentItemText.Name(catalogGpu);
                var selectedCard = miningCapacity?.Cards.ElementAtOrDefault(gpuPosition);
                var status = selectedCard != null && selectedCard.Reason.Length > 0 ? ReasonName(selectedCard.Reason) :
                    gpu.IsCoprocessor ? LanguageText.Get("serverroom.item.array_coprocessor_bonus") : H("card_eligible");
                label.text = gpu.IsCoprocessor ? $"{slotNumber} · {name}\n{status}" :
                    H("installed_gpu", slotNumber, name, gpu.MemoryGB, VramMinimum(ServerRoomMarket.CoinIndex(reference.CoinId)), status);
            }
            Bind(installedRows[row], M2("remove"), editableParts,
                () => Execute(() => owner.ServerRoom.Remove(selectedRack, part.Kind, part.Index)));
        }
        if (installed.Length == 0) installedHeading.text = M2("empty_list");
        Pager(false, installed.Length);
        FillSources(owner.ServerRoom.AvailableParts(partKind), false, info, editableParts);
    }

    private void SetPartKind(string kind)
    { ClearFocus(); partKind = kind; sourcePage = 0; RefreshContent(); SyncInteraction(); }

    private void FillSources(IReadOnlyList<WorkroomStorageState.Record> records, bool bodies,
        WorkroomMachineAssembly.MachineInfo info, bool movable)
    {
        var byId = records.ToDictionary(record => record.Id, StringComparer.Ordinal);
        var page = ServerRackDisplay.Sources(records.Select(record => new ServerRackDisplay.Source(
            record.Id, record.Place, record.Item.Identifier, record.Item.DisplayName, record.Item.Value)), sourcePage, PageSize);
        sourcePage = page.Page;
        var space = true;
        if (!bodies && info != null)
        {
            if (!ServerRoomMachine.TryDefinition(info.Body.Identifier, out var definition))
                throw new InvalidOperationException(M2("unavailable", ""));
            space = ServerRoomRackRules.FirstSlot(definition.Model, partKind,
                info.Parts.Select(part => new ServerRoomRackRules.Slot(part.Kind, part.Index))) >= 0;
        }
        for (var row = 0; row < PageSize; row++)
        {
            if (row >= page.Rows.Count) continue;
            var source = page.Rows[row]; var record = byId[source.Id];
            var label = sourceTexts[row]; label.gameObject.SetActive(true);
            var intact = bodies ? ServerRoomMachine.PartsAvailable(record.Item.Nodes[0].Machine) &&
                (!CollectionHardwareProfiles.IsDoctorBody(record.Item.Identifier) || !ItemSnapshotFacts.SnapshotBroken(record.Item)) :
                ServerRoomMachine.IntactComponent(record.Item);
            label.text = M2("source_row", source.Name, M2(source.Place), source.Value);
            if (bodies && record.Item.Nodes.Count > 0 && SavedMaintenance(record.Item.Nodes[0].UniqueId) is { } savedHealth)
                label.text += H("source_health", Number(savedHealth.Health));
            var action = new ServerRackDisplay.ActionState(bodies, movable, intact, space);
            Bind(sourceRows[row], M2(action.ActionKey), action.Allowed, () => Execute(() => bodies
                    ? owner.ServerRoom.RackBody(selectedRack, record.Id)
                    : owner.ServerRoom.Install(selectedRack, record.Id)));
        }
        if (page.Count == 0) sourceHeading.text = M2("empty_list");
        Pager(true, page.Count);
    }

    private ServerRoomState.Maintenance SavedMaintenance(int uniqueId) =>
        owner.ServerRoom.Current?.Maintenance.FirstOrDefault(m => m.UniqueId == uniqueId);

    private void Pager(bool source, int count)
    {
        var page = source ? sourcePage : installedPage;
        var previous = source ? sourcePrevious : installedPrevious; var next = source ? sourceNext : installedNext;
        var label = source ? sourcePageLabel : installedPageLabel;
        label.text = M2("page", page + 1, Math.Max(1, (count + PageSize - 1) / PageSize));
        Bind(previous, M2("previous"), page > 0, () =>
        { if (source) sourcePage--; else installedPage--; ClearFocus(); RefreshContent(); SyncInteraction(); });
        Bind(next, M2("next"), (page + 1) * PageSize < count, () =>
        { if (source) sourcePage++; else installedPage++; ClearFocus(); RefreshContent(); SyncInteraction(); });
    }

    private void SyncInteraction()
    {
        var ready = built && !disposing && visible && interactive;
        var laptop = LaptopVisible;
        var open = panelState.IsOpen;
        var blocks = panelState.BlocksInput;
        if (!laptop) sceneHover?.Update(ready && !blocks, false);
        var modal = confirmation != null;
        var canType = ready && open && !browserMinimized && !modal;
        var tradeInput = canType && mode == PanelMode.Computer && selectedPage == 2 &&
            hardcorePage == HardcorePage.None && UiElements.Alive(quantity) &&
            owner.ServerRoom.Current is { } current && TradingReady(current);
        var productionInput = canType && mode == PanelMode.Production && !commandBusy;
        var policyInput = canType && mode == PanelMode.Computer && hardcorePage == HardcorePage.AutoSale && policyDraft?.Kind != 0;
        var next = (ready, laptop, open, blocks, commandBusy, browserMinimized, modal, tradeInput, productionInput, policyInput);
        if (appliedInteraction == next) return;
        if (!laptop && sceneHover != null)
            foreach (var button in sceneButtons) button.interactable = ready && !blocks;
        // Every panel button belongs to an ActionWidget. Apply its final state
        // once: a generic enable pass restarted disabled ColorTint every frame.
        foreach (var widget in widgets)
            widget.Control.interactable = ready && panelState.IsOpen && !commandBusy && widget.Allowed &&
                (!modal || ReferenceEquals(widget, confirmAccept) || ReferenceEquals(widget, confirmCancel) || ReferenceEquals(widget, confirmDetails) || ReferenceEquals(widget, confirmPrevious) || ReferenceEquals(widget, confirmNext) || ReferenceEquals(widget, browserTheme) ||
                    ReferenceEquals(widget, browserMinimize) || ReferenceEquals(widget, taskbarExit) ||
                    browserMinimized && (desktopSites.Contains(widget) || taskbarSites.Contains(widget)));
        if (UiElements.Alive(quantity)) quantity.interactable = tradeInput;
        foreach (var card in productionCards) card.Quantity.interactable = productionInput;
        foreach (var input in minimumInputs) input.interactable = policyInput;
        panelMask.SetActive(panelState.BlocksInput);
        panelFace.SetActive(panelState.IsOpen);
        appliedInteraction = next;
    }

    private static bool InputNeutral() => WorkroomNativeContext.InputNeutral() &&
        !Input.GetKey(KeyCode.Escape) && !Input.GetKeyDown(KeyCode.Escape) && !Input.GetKeyUp(KeyCode.Escape);

    public void Dispose()
    {
        generation++;
        disposing = true;
        visible = interactive = false;
        returnToWorkroom = null;
        confirmation = null;
        var cleanup = new OwnedUiCleanup();
        cleanup.Run("serverroom.focus", ClearFocus);
        cleanup.Run("serverroom.entry-hover", () => { sceneHover?.Dispose(); sceneHover = null; });
        cleanup.Run("serverroom.canvas.stop", () => OwnedUiCleanup.DeactivateCanvas(canvas));
        cleanup.Run("serverroom.canvas.destroy", () =>
        {
            WorkroomNativeContext.ForgetLetterboxCanvases(canvas, null, null);
            UiElements.Destroy(canvas);
            canvas = null;
        });
        cleanup.ThrowIfFailed();
        // A failed stage preserves all remaining references until a later retry.
        roomSpace = panelSpace = panelMask = panelFace = tabs = slotDiagram = null;
        backdrop = roomBackground = null;
        panelTitle = panelBody = slotStatus = null;
        font = null;
        sceneButtons.Clear(); panelButtons.Clear();
        allLabels.Clear(); rackLabels.Clear(); rackLamps.Clear(); rackHoverDetails.Clear(); rackMachines.Clear(); widgets.Clear(); sourceRows.Clear(); installedRows.Clear();
        sourceTexts.Clear(); installedTexts.Clear();
        actions = lists = null;
        m3Content = overviewPage = miningPage = tradingPage = operationPage = chart = confirmShield = confirmFace = null;
        quantity = null; confirmation = null; keyboardOwned = false; inputNeutralFrames = 0;
        confirmDetails = null; confirmationSummary = confirmationDetails = confirmationAcceptLabel = ""; confirmationExpanded = false; confirmationBrown = false; confirmPage = 0;
        overviewCards.Clear(); coinTabs.Clear(); leaseRows.Clear(); minerTexts.Clear();
        minerPower.Clear(); minerCoin.Clear(); minerUp.Clear(); minerDown.Clear(); minerConfigure.Clear(); chartLines.Clear();
        ReleaseChartReferences();
        miningSummary = miningOutput = miningPager = tradingSummary = tradingHint = chartHigh = chartLow = chartDays = null;
        operationSummary = operationUpgrade = operationLease = operationPager = confirmText = null;
        miningPrevious = miningNext = tradeBuy = tradeSell = tradeAll = operationPower = operationCooling = operationCatalog = null;
        operationPrevious = operationNext = leaseThree = leaseFive = leaseSeven = confirmAccept = confirmCancel = rackPower = rackOperate = null;
        noticeLabel = sourceHeading = installedHeading = sourcePageLabel = installedPageLabel = null;
        primaryAction = backAction = takeAction = null;
        sourcePrevious = sourceNext = installedPrevious = installedNext = cpuChoice = ramChoice = null;
        ReleaseBrowserReferences();
        panelState.Reset();
        sampleFrame = escapeFrame = -1;
        built = disposing = false;
        selectedRack = -1; sourcePage = installedPage = selectedPage = 0;
        notice = ""; appliedInteraction = null; renderedRevision = null; commandBusy = noticeIsError = false; lastCommandFrame = -1;
    }
}
