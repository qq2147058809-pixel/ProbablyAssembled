#nullable disable
using System;
using static PCExpansion.ServerRoomDisplay;
using Forecast = PCExpansion.ServerRoomEconomy.Forecast;
using ReportEntry = PCExpansion.ServerRoomReportDisplay.Card;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using BrowserTone = PCExpansion.ServerRoomBrowserPalette.Tone;

namespace PCExpansion;

// Presentation only. All operations publish through the existing validated commands;
// operating, production, depth, maintenance and lease amounts come from the core.
internal sealed partial class ServerRoomView
{
    private enum HardcorePage { None, Forecast, Machine, Network, AutoSale, Ledger, Guide, Trade, Hardware }
    private HardcorePage hardcorePage;
    private GameObject hardcoreRoot;
    private TextMeshProUGUI hardcoreTitle, hardcoreBody, hardcoreFoot;
    private readonly List<ActionWidget> hardcoreLinks = new(), hardcoreActions = new();
    private readonly List<TMP_InputField> minimumInputs = new();
    private readonly List<TextMeshProUGUI> policyCoinLabels = new();
    private readonly List<ActionWidget> policyUp = new(), policyDown = new();
    private GameObject policyRows, policyTable, policyDraftBar;
    private ActionWidget policyApply, policyReload, policyHelp;
    private ActionWidget machineDownshift;
    private TextMeshProUGUI machineDownshiftCaption;
    private readonly List<TextMeshProUGUI> minimumErrors = new();
    private readonly List<ReportVisual> reportVisuals = new();
    private sealed class ReportVisual
    {
        internal GameObject Root, Face;
        internal TextMeshProUGUI Title;
        internal readonly List<TextMeshProUGUI> Headers = new(), Values = new();
        internal readonly List<GameObject> Cells = new();
    }

    private ActionWidget overviewMore, tradeDetails, tradeAutoSale, collectionCoin;
    private string machineRecord = "";
    private int machineTab, networkCoin, ledgerWindow, ledgerTab, ledgerDay, reportPage, guidePage;
    private bool updatingHardcoreInputs, updatingTradeInput;
    private readonly string[] tradeInputs = { "0.1", "0.1", "0.1", "0.1", "0.1" };
    private readonly long?[] exactTradeInputs = new long?[5];
    private ServerRoomPolicyDraft policyDraft;
    private bool HardcoreAlive
    {
        get
        {
            if (!UiElements.Alive(hardcoreRoot) || !UiElements.Alive(policyRows) || minimumInputs.Count != 5) return false;
            foreach (var input in minimumInputs) if (!UiElements.Alive(input)) return false;
            return true;
        }
    }

    private static ServerRoomPolicyDraft ReadPolicyDraft(ServerRoomState.AutoSalePolicy policy) =>
        new(policy.Kind, policy.Percent, policy.CoinOrder, policy.MinimumNetPrices);
    private bool ReadPolicy(out ServerRoomState.AutoSalePolicy policy, out int invalidCoin)
    {
        policy = null;
        if (!policyDraft.TryRead(out var prices, out invalidCoin)) return false;
        policy = new ServerRoomState.AutoSalePolicy {
            Kind = policyDraft.Kind, Percent = policyDraft.Percent,
            CoinOrder = new List<int>(policyDraft.Order), MinimumNetPrices = new List<decimal>(prices) };
        return true;
    }
    private static string H(string key, params object[] arguments) => LanguageText.Get("serverroom.hardcore." + key, arguments);
    private static string ModeName(int mode) => H("mode_" + mode);
    private static string PoolName(int pool) => H("pool_" + pool);
    private static string ReasonName(string reason) => reason.Length == 0 ? M3("running") : H("reason_" + reason);
    private static string PlanReason(Forecast forecast, string id)
    {
        var machine = forecast?.Plan.Machines.FirstOrDefault(m => m.RecordId == id);
        return machine == null ? M3("stopped") : ReasonName(machine.Reason);
    }
    private bool AnyBrowserInputFocused()
    {
        if (UiElements.Alive(quantity) && quantity.isFocused) return true;
        foreach (var input in minimumInputs)
            if (UiElements.Alive(input) && input.isFocused) return true;
        foreach (var card in productionCards)
            if (card.Quantity.isFocused) return true;
        return false;
    }
    private void ClearHardcoreFocus()
    {
        foreach (var input in minimumInputs)
            if (UiElements.Alive(input) && input.isFocused)
            { keyboardOwned = true; inputNeutralFrames = 0; input.DeactivateInputField(); }
    }
    private void InitializeDraft(ServerRoomState.Document current)
    {
        if (current != null) policyDraft ??= ReadPolicyDraft(current.AutoSale);
    }
    private void SaveTradeInput()
    { if (UiElements.Alive(quantity)) tradeInputs[Math.Clamp(selectedCoin, 0, 4)] = quantity.text; }
    private void RestoreTradeInput()
    {
        if (!UiElements.Alive(quantity)) return;
        updatingTradeInput = true;
        try { quantity.text = tradeInputs[Math.Clamp(selectedCoin, 0, 4)]; }
        finally { updatingTradeInput = false; }
    }
    private void TradeInputChanged()
    {
        if (updatingTradeInput) return;
        SaveTradeInput(); exactTradeInputs[Math.Clamp(selectedCoin, 0, 4)] = null;
        RefreshBrowserTradeAmount();
    }
    private bool ReadTradeInput(out long units, out string error)
    {
        var exact = exactTradeInputs[selectedCoin];
        if (exact.HasValue) { units = exact.Value; error = ""; return true; }
        var input = quantity.text; // Control access is outside the pure parse refusal boundary.
        return ServerRoomTradeMath.TryParseUnits(input, out units, out error);
    }
    private void FillTradeMaximum(long units)
    {
        exactTradeInputs[selectedCoin] = units; tradeInputs[selectedCoin] = Quantity(units);
        RestoreTradeInput(); RefreshBrowserTradeAmount();
    }

    private void DrawHardcorePages()
    {
        for (var i = 0; i < 5; i++)
        {
            var link = Widget(browserSidebar.transform, "HardcoreLink" + i, 9, 153 + i * 46, 126, 39);
            link.Label.fontSize = 15; hardcoreLinks.Add(link);
        }
        hardcoreRoot = BrowserPage("HardcoreDetails", true);
        var parent = hardcoreRoot.transform;
        hardcoreTitle = WebLabel(parent, "Title", "", 20, 10, 710, 32, 22);
        hardcoreBody = WebLabel(parent, "Body", "", 20, 100, 936, 299, 16, true, true);
        hardcoreBody.overflowMode = TextOverflowModes.Ellipsis;
        hardcoreFoot = BrowserText(parent, "Foot", "", 16, 420, 930, 40, 11, WebMuted, wrap: true);
        hardcoreTitle.fontSize = 19; SetBrowserTone(hardcoreTitle, WebBlue);
        for (var i = 0; i < 18; i++) { hardcoreActions.Add(Widget(parent, "Action" + i, 0, 0, 100, 32)); CompactWidget(hardcoreActions[i]); }
        machineDownshift = Widget(parent, "AutoDownshift", 20, 250, 36, 20); MakeSwitch(machineDownshift);
        machineDownshiftCaption = BrowserText(parent, "DownshiftCaption", "", 64, 244, 330, 32, 12.5f, WebMuted);
        // A bounded, reusable presentation pool. Page navigation only rebinds these controls.
        for (var row = 0; row < 4; row++)
        {
            var visual = new ReportVisual();
            visual.Root = UiElements.New("ReportRow" + row, parent);
            visual.Face = BrowserCard(visual.Root.transform, "Card", 0, 0, 930, 60);
            visual.Title = BrowserText(visual.Root.transform, "Section", "", 12, 4, 906, 24, 13, WebBlue, strong: true);
            for (var column = 0; column < 8; column++)
            {
                visual.Cells.Add(BrowserCard(visual.Root.transform, "Metric" + column, 0, 0, 100, 60));
                visual.Headers.Add(BrowserText(visual.Root.transform, "Heading" + column, "", 0, 0, 100, 20, 11, WebMuted, wrap: true));
                var value = BrowserText(visual.Root.transform, "Value" + column, "", 0, 0, 100, 40, 16, wrap: true);
                value.alignment = TextAlignmentOptions.TopLeft; value.richText = false; visual.Values.Add(value);
            }
            visual.Root.SetActive(false); reportVisuals.Add(visual);
        }
        policyTable = BrowserCard(parent, "PolicyTable", 16, 139, 930, 238);
        BrowserText(policyTable.transform, "OrderHeader", H("ui_sale_order"), 12, 0, 300, 26, 10.5f, WebMuted);
        BrowserText(policyTable.transform, "MinimumHeader", H("ui_minimum_net"), 344, 0, 568, 26, 10.5f, WebMuted);
        policyRows = UiElements.New("AutoSaleCoinOrder", policyTable.transform);
        UiElements.Place(policyRows, 4, 30, 922, 208);
        policyDraftBar = BrowserCard(parent, "PolicyDraftBar", 16, 379, 930, 81, edge: WebBrown);
        policyDraftBar.transform.SetAsFirstSibling();
        policyApply = Widget(policyDraftBar.transform, "Apply", 12, 4, 220, 32);
        policyReload = Widget(policyDraftBar.transform, "Reload", 244, 4, 220, 32);
        policyHelp = Widget(policyDraftBar.transform, "Help", 476, 4, 220, 32);
        foreach (var widget in new[] { policyApply, policyReload, policyHelp }) CompactWidget(widget);
        policyTable.SetActive(false); policyDraftBar.SetActive(false);
        for (var i = 0; i < 5; i++)
        {
            var row = i;
            if (i > 0) BrowserBox(policyRows.transform, "RowLine" + i, 8, i * 41 - 2, 906, 1, WebLine);
            policyCoinLabels.Add(BrowserText(policyRows.transform, "Coin" + i, "", 8, i * 41, 212, 34, 16));
            policyUp.Add(Widget(policyRows.transform, "Up" + i, 228, i * 41, 35, 32));
            policyDown.Add(Widget(policyRows.transform, "Down" + i, 270, i * 41, 35, 32));
            var input = MakeMinimumInput(policyRows.transform, i);
            var changed = BindView(() =>
            {
                if (updatingHardcoreInputs || policyDraft == null) return;
                policyDraft.SetMinimum(policyDraft.Order[row], input.text);
                if (hardcorePage == HardcorePage.AutoSale) { RefreshPolicyDraftStrip(); ValidateMinimum(row); }
            });
            input.onValueChanged.AddListener(new UnityAction<string>(_ => changed()));
            minimumInputs.Add(input);
            minimumErrors.Add(BrowserText(policyRows.transform, "Error" + i, "", 714, i * 41, 204, 38, 10.5f, BrowserTone.Error, wrap: true));
        }
        policyRows.SetActive(false);
    }
    private TMP_InputField MakeMinimumInput(Transform parent, int row)
    {
        var background = UiElements.Image(parent, "Minimum" + row, ServerRoomBrowserTheme.ColorFor(WebPaper), true);
        UiSurfaceAssets.Fill(background);
        UiElements.Place(background.gameObject, 340, row * 41, 360, 34);
        SetBrowserTone(background, WebPaper); WebBorder(background.transform, "Border", 0, 0, 360, 34);
        var viewport = UiElements.New("Viewport", background.transform);
        UiElements.Place(viewport, 8, 0, 344, 34); viewport.AddComponent<RectMask2D>();
        var text = WebLabel(viewport.transform, "Text", "", 0, 0, 344, 34, 16);
        var placeholder = WebLabel(viewport.transform, "Placeholder", H("minimum_placeholder"), 0, 0, 344, 34, 14, true, false, WebMuted);
        var input = background.gameObject.AddComponent<TMP_InputField>();
        input.targetGraphic = background; input.textViewport = UiElements.Rect(viewport); input.textComponent = text;
        input.placeholder = placeholder; input.fontAsset = font; input.pointSize = 16;
        input.lineType = TMP_InputField.LineType.SingleLine; input.contentType = TMP_InputField.ContentType.Standard;
        input.characterLimit = 30; input.richText = false; input.restoreOriginalTextOnEscape = false;
        input.navigation = new Navigation { mode = Navigation.Mode.None }; input.customCaretColor = true;
        input.caretColor = ServerRoomBrowserTheme.ColorFor(WebInk); input.selectionColor = ServerRoomBrowserTheme.Selection;
        RegisterBrowserSelectable(input); return input;
    }
    private void OpenHardcore(HardcorePage page)
    {
        var route = page switch {
            HardcorePage.Forecast => new ServerRoomBrowserNavigation.Route(ServerRoomBrowserNavigation.Page.Forecast),
            HardcorePage.Machine => new ServerRoomBrowserNavigation.Route(ServerRoomBrowserNavigation.Page.Machine,
                owner.ServerRoom.Current.Racks.Single(r => r.RecordId == machineRecord).RackIndex),
            HardcorePage.Network => new ServerRoomBrowserNavigation.Route(ServerRoomBrowserNavigation.Page.Network, networkCoin),
            HardcorePage.AutoSale => new ServerRoomBrowserNavigation.Route(ServerRoomBrowserNavigation.Page.AutoSale),
            HardcorePage.Ledger => new ServerRoomBrowserNavigation.Route(ServerRoomBrowserNavigation.Page.Ledger),
            HardcorePage.Guide => new ServerRoomBrowserNavigation.Route(ServerRoomBrowserNavigation.Page.Guide, guidePage),
            HardcorePage.Trade => new ServerRoomBrowserNavigation.Route(ServerRoomBrowserNavigation.Page.TradeDetails, selectedCoin),
            HardcorePage.Hardware => new ServerRoomBrowserNavigation.Route(ServerRoomBrowserNavigation.Page.HardwarePerformance),
            _ => new ServerRoomBrowserNavigation.Route(ServerRoomBrowserNavigation.Page.Overview)
        };
        reportPage = 0; NavigateBrowser(route);
    }
    private void OpenMachine(string record)
    { machineRecord = record; machineTab = reportPage = 0; OpenHardcore(HardcorePage.Machine); }
    private void RefreshHardcoreNavigation()
    {
        var pages = new[] { HardcorePage.Network, HardcorePage.AutoSale, HardcorePage.Ledger, HardcorePage.Guide, HardcorePage.Hardware };
        var keys = new[] { "network", "autosale", "ledger", "guide", "hardware_preview" };
        for (var i = 0; i < hardcoreLinks.Count; i++)
        {
            var page = pages[i];
            Bind(hardcoreLinks[i], H(keys[i]), true, () => OpenHardcore(page));
            StyleWidget(hardcoreLinks[i], hardcorePage == page ? WebSelected : BrowserTone.Sidebar, hardcorePage == page ? WebBlue : WebMuted);
        }
        if (hardcorePage != HardcorePage.None && mode == PanelMode.Computer)
            browserAddress.text = "room.pce.test/" + hardcorePage.ToString().ToLowerInvariant();
    }
    private void RefreshHardcore(ServerRoomState.Document current)
    {
        var enabled = owner.ServerRoom.Ready && current?.Enabled == true;
        hardcoreRoot.SetActive(enabled && mode == PanelMode.Computer && hardcorePage != HardcorePage.None);
        policyRows.SetActive(false); policyTable.SetActive(false); policyDraftBar.SetActive(false);
        machineDownshiftCaption.gameObject.SetActive(false);
        foreach (var row in reportVisuals) row.Root.SetActive(false);
        if (!enabled || mode != PanelMode.Computer) return;
        if (hardcorePage == HardcorePage.None)
        {
            if (selectedPage == 0) Bind(overviewMore, H("forecast"), true, () => OpenHardcore(HardcorePage.Forecast));
            if (selectedPage == 2)
            {
                Bind(collectionCoin, LanguageText.Get(CollectionAcquisition.Ever("limited_coin") ? "collection.acquisition.coin_claimed" : "collection.acquisition.coin_claim"),
                    CollectionAcquisition.CoinEligible && !CollectionAcquisition.Ever("limited_coin"), () =>
                    { if (CollectionAcquisition.CoinEligible) owner.CollectionRewards.Request("limited_coin", "mining:commemoration"); });
                Bind(tradeDetails, H("trade_details"), true, () => OpenHardcore(HardcorePage.Trade));
                Bind(tradeAutoSale, H("autosale"), true, () => OpenHardcore(HardcorePage.AutoSale));
            }
            return;
        }
        overviewPage.SetActive(false); miningPage.SetActive(false); tradingPage.SetActive(false); operationPage.SetActive(false);
        hardcoreBody.gameObject.SetActive(false); hardcoreBody.text = ""; hardcoreFoot.text = "";
        UiElements.Place(hardcoreFoot.gameObject, 16, 420, 930, 40);
        hardcoreFoot.alignment = TextAlignmentOptions.MidlineLeft;
        hardcoreTitle.text = H(hardcorePage.ToString().ToLowerInvariant());
        Act(17, H("return"), 756, 10, 200, () => ApplyBrowserRoute(browserNavigation.CanGoBack ? browserNavigation.Back() :
            new ServerRoomBrowserNavigation.Route(ServerRoomBrowserNavigation.Page.Overview)));
        switch (hardcorePage)
        {
            case HardcorePage.Forecast: RefreshHardcoreForecast(current); break;
            case HardcorePage.Machine: RefreshHardcoreMachine(current); break;
            case HardcorePage.Network: RefreshHardcoreNetwork(current); break;
            case HardcorePage.AutoSale: RefreshHardcorePolicy(current); break;
            case HardcorePage.Ledger: RefreshHardcoreLedger(current); break;
            case HardcorePage.Guide: RefreshHardcoreGuide(); break;
            case HardcorePage.Trade: RefreshHardcoreTrade(current); break;
            case HardcorePage.Hardware: RefreshHardcoreHardware(); break;
        }
    }
    private void Act(int index, string label, float x, float y, float width, Action action, bool allowed = true, bool selected = false)
    {
        var widget = hardcoreActions[index]; UiElements.Place(widget.Root, x, y, width, 34);
        UiElements.Place(widget.Label.gameObject, 4, 0, width - 8, 34);
        Bind(widget, label, allowed, action); CompactWidget(widget, 12, selected);
        StyleWidget(widget, selected ? WebSelected : WebPaper, selected ? WebBlue : WebInk);
    }
    private void RepaintHardcore() { ClearFocus(); RefreshContent(); SyncInteraction(); }
    // Pagination uses TMP measurement, never a character-count truncation or translated-text parser.
    // Every returned chunk is an exact consecutive slice of the input, including whitespace.
    private static List<string> BrowserTextPages(TextMeshProUGUI measure, string text, float width, float height)
    {
        var pages = new List<string>();
        if (string.IsNullOrEmpty(text)) { pages.Add(""); return pages; }
        var offset = 0;
        while (offset < text.Length)
        {
            var remaining = text[offset..];
            if (measure.GetPreferredValues(remaining, width, float.PositiveInfinity).y <= height + .1f) { pages.Add(remaining); break; }
            var low = 1; var high = remaining.Length;
            while (low < high)
            {
                var middle = (low + high + 1) / 2;
                var fits = measure.GetPreferredValues(remaining[..middle], width, float.PositiveInfinity).y <= height + .1f;
                if (fits) low = middle; else high = middle - 1;
            }
            var count = low;
            if (count < remaining.Length && char.IsHighSurrogate(remaining[count - 1]) && char.IsLowSurrogate(remaining[count])) count--;
            if (count <= 0) count = Math.Min(remaining.Length, char.IsHighSurrogate(remaining[0]) ? 2 : 1);
            pages.Add(remaining[..count]); offset += count;
        }
        return pages;
    }
    private static ReportEntry Info(string title, string text, BrowserTone tone = WebInk) =>
        new() { Title = title, Values = new[] { text }, Tone = tone };
    private static ReportEntry Data(string title, string[] headings, params string[] values) =>
        new() { Title = title, Headers = headings, Values = values };
    private static ReportEntry Metrics(string[] headings, params string[] values) =>
        new() { Headers = headings, Values = values, Metric = true };

    private float ReportEntryHeight(ReportEntry entry)
    {
        var width = ServerRoomReportDisplay.ValueWidth(entry);
        var title = entry.Title.Length > 0 ? 26 : 0;
        var header = entry.Headers.Length > 0 ? 28 : 0;
        var height = 0f;
        var measure = reportVisuals[0].Values[0]; measure.fontSize = entry.Metric ? 17 : 16;
        foreach (var value in entry.Values) height = Math.Max(height, measure.GetPreferredValues(value ?? "", width, float.PositiveInfinity).y);
        return Math.Max(entry.Metric ? 66 : 30, title + header + height + 16);
    }
    private void ShowCards(IReadOnlyList<ReportEntry> entries, string foot = "", float top = 100, float bottom = 366, float pagerY = 380)
    {
        var expanded = new List<ReportEntry>(); var areaHeight = bottom - top;
        foreach (var source in entries.Concat(string.IsNullOrEmpty(foot) ? Array.Empty<ReportEntry>() : new[] { Info(H("ui_notes"), foot, WebMuted) }))
        {
            if (source.Values.Length == 0 || source.Values.Length > 8) throw new InvalidOperationException("Invalid report column count.");
            var cellWidth = ServerRoomReportDisplay.ValueWidth(source);
            var available = Math.Max(20, areaHeight - (source.Title.Length > 0 ? 26 : 0) - (source.Headers.Length > 0 ? 28 : 0) - 16);
            var measure = reportVisuals[0].Values[0]; measure.fontSize = source.Metric ? 17 : 16;
            var chunks = source.Values.Select(value => BrowserTextPages(measure, value ?? "", cellWidth, available)).ToArray();
            for (var part = 0; part < chunks.Max(v => v.Count); part++)
                expanded.Add(new ReportEntry { Title = source.Title, Headers = source.Headers, Tone = source.Tone, Metric = source.Metric,
                    Values = chunks.Select(values => part < values.Count ? values[part] : "").ToArray() });
        }
        if (expanded.Count == 0) expanded.Add(Info("", H("ui_no_data"), WebMuted));
        var layout = ServerRoomReportDisplay.Pages(expanded.Select(ReportEntryHeight).ToArray(), areaHeight, reportVisuals.Count);
        reportPage = Math.Clamp(reportPage, 0, layout.Count - 1);
        var pageEntries = layout[reportPage].Select(index => expanded[index]).ToArray();
        var y = top;
        for (var row = 0; row < reportVisuals.Count; row++)
        {
            var visual = reportVisuals[row]; visual.Root.SetActive(row < pageEntries.Length);
            if (row >= pageEntries.Length) continue;
            var entry = pageEntries[row]; var height = ReportEntryHeight(entry);
            UiElements.Place(visual.Root, 16, y, 930, height);
            visual.Face.SetActive(!entry.Metric); ResizeBrowserCard(visual.Face, 930, height);
            visual.Title.text = entry.Title; visual.Title.gameObject.SetActive(entry.Title.Length > 0);
            SetBrowserTone(visual.Title, entry.Tone == BrowserTone.Error ? BrowserTone.Error : WebBlue);
            var cellWidth = ServerRoomReportDisplay.ValueWidth(entry);
            var titleHeight = entry.Title.Length > 0 ? 26 : 0; var headerHeight = entry.Headers.Length > 0 ? 28 : 0;
            for (var column = 0; column < 8; column++)
            {
                var active = column < entry.Values.Length;
                visual.Cells[column].SetActive(active && entry.Metric); visual.Headers[column].gameObject.SetActive(active && entry.Headers.Length > 0);
                visual.Values[column].gameObject.SetActive(active); if (!active) continue;
                var x = 12 + column * (cellWidth + (entry.Metric ? 36 : 12));
                if (entry.Metric) { UiElements.Place(visual.Cells[column], x - 12, 0, cellWidth + 24, height); ResizeBrowserCard(visual.Cells[column], cellWidth + 24, height); }
                visual.Headers[column].text = column < entry.Headers.Length ? entry.Headers[column] : "";
                visual.Headers[column].richText = false;
                UiElements.Place(visual.Headers[column].gameObject, x, titleHeight + 5, cellWidth, headerHeight);
                var label = visual.Values[column]; label.fontSize = entry.Metric ? 17 : 16; label.text = entry.Values[column];
                SetBrowserTone(label, entry.Tone);
                label.alignment = entry.Values.Length == 1 ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.TopRight;
                UiElements.Place(label.gameObject, x, titleHeight + headerHeight + 7, cellWidth, height - titleHeight - headerHeight - 12);
            }
            y += height + 6;
        }
        var guide = hardcorePage == HardcorePage.Guide;
        hardcoreFoot.text = H("report_page", reportPage + 1, layout.Count);
        if (guide)
        {
            UiElements.Place(hardcoreFoot.gameObject, 130, pagerY, 110, 28);
            hardcoreFoot.alignment = TextAlignmentOptions.Center;
        }
        else hardcoreFoot.text += "  " + H("ui_full_report");
        Act(14, M2("previous"), 16, pagerY, 112, () => { reportPage--; RepaintHardcore(); }, reportPage > 0);
        Act(15, M2("next"), guide ? 242 : 140, pagerY, 112, () => { reportPage++; RepaintHardcore(); }, reportPage + 1 < layout.Count);
    }
    private static void ResizeBrowserCard(GameObject card, float width, float height)
    {
        var rect = UiElements.Rect(card); rect.sizeDelta = new Vector2(width, height);
        var border = card.transform.Find("Border");
        if (border != null) UiElements.Place(border.gameObject, 0, 0, width, height);
    }
    private void RefreshHardcoreForecast(ServerRoomState.Document current)
    {
        var facts = ViewFacts(current).Machines; var forecast = ViewFacts(current).Forecast;
        if (forecast == null) { SuspendRead(); return; }
        var budget = ServerRoomEconomy.ForecastBudget(current, facts, owner.ServerRoom.Benefits);
        var net = ServerRoomDisplay.ReferenceNet(current.Market.Prices, forecast.Produced, forecast.Payable);
        var rows = new List<ReportEntry> {
            Metrics(new[] { Web("cash"), H("ui_night_demand"), H("ui_night_payable"), H("ui_net") }, PriceNumber(Cash()), PriceNumber(forecast.Demand), PriceNumber(forecast.Payable), PriceNumber(net)),
            Data(H("ui_budget"), new[] { H("ui_three_nights") }, PriceNumber(budget)),
            Data(H("ui_capacity_title"), new[] { H("ui_power"), H("ui_cooling"), H("ui_lease_reserved") },
                Number(forecast.Plan.DeviceWatts * 1.15m) + " / " + ServerRoomEconomy.PowerLimit(current, owner.ServerRoom.Benefits) + " W",
                Number(forecast.Plan.DeviceWatts) + " / " + ServerRoomEconomy.HeatLimit(current, owner.ServerRoom.Benefits) + " W", Number(forecast.Plan.LeaseWatts) + " W"),
            Info(H("ui_electricity"), H("electricity", Number(current.Network.ElectricityFactor), current.Network.ElectricityDaysRemaining,
                current.Network.ElectricityNextDuration > 0 ? H("electricity_announced", Number(current.Network.ElectricityNextFactor), current.Network.ElectricityNextDuration) : H("electricity_unannounced")))
        };
        for (var coin = 0; coin < 5; coin++)
            if (forecast.Produced[coin] != 0) rows.Add(Data(H("ui_production"), new[] { H("ui_coin"), H("ui_produced"), H("ui_reference"), H("network_pool") },
                CoinName(ServerRoomState.CoinIds[coin]), PriceNumber(forecast.Produced[coin]), PriceNumber(forecast.Produced[coin] * current.Market.Prices[coin]), PoolName(current.Coins[coin].Pool)));
        foreach (var rack in current.Racks.Where(r => r.Kind == "mining"))
        {
            var plan = forecast.Plan.Machines.FirstOrDefault(m => m.RecordId == rack.RecordId); var health = ServerRoomEconomy.Health(current, rack.UniqueId);
            if (plan is { Runs: false } || health < 60 || !rack.PoweredOn)
            {
                var row = Data(H("ui_attention"), new[] { H("ui_rack"), H("ui_reason"), H("ui_health") }, (rack.RackIndex + 1).ToString("00"),
                    rack.PoweredOn ? PlanReason(forecast, rack.RecordId) : M3("manual_stop"), Number(health));
                row.Tone = BrowserTone.Error; rows.Add(row);
            }
        }
        ShowCards(rows, H("forecast_disclaimer"));
        Act(0, H("guide"), 16, 54, 180, () => OpenHardcore(HardcorePage.Guide));
        Act(1, H("autosale"), 208, 54, 180, () => OpenHardcore(HardcorePage.AutoSale));
    }
    private void RefreshHardcoreMachine(ServerRoomState.Document current)
    {
        var rack = current.Racks.FirstOrDefault(r => r.RecordId == machineRecord && r.Kind == "mining");
        if (rack == null) { ShowCards(new[] { Info("", H("machine_missing"), WebMuted) }); return; }
        var facts = ViewFacts(current).Machines; var fact = facts.Single(f => f.RecordId == rack.RecordId);
        var health = ServerRoomEconomy.Health(current, rack.UniqueId); var forecast = ViewFacts(current).Forecast;
        if (forecast == null) { SuspendRead(); return; }
        var plan = forecast.Plan.Machines.FirstOrDefault(m => m.RecordId == rack.RecordId);
        hardcoreTitle.text = H("machine_title", rack.RackIndex + 1, fact.Tier);
        Act(0, H("run_settings"), 16, 54, 180, () => { machineTab = 0; reportPage = 0; RepaintHardcore(); }, selected: machineTab == 0);
        Act(1, H("algorithm_details"), 208, 54, 180, () => { machineTab = 1; reportPage = 0; RepaintHardcore(); }, selected: machineTab == 1);
        Act(2, H("parts"), 400, 54, 180, () => OpenSlot(rack.RackIndex + 1));
        for (var tab = 0; tab < 3; tab++) CompactWidget(hardcoreActions[tab], 12, true);
        if (machineTab == 1)
        {
            var rows = new List<ReportEntry>();
            for (var coin = 0; coin < 5; coin++)
            {
                var capacity = ServerRoomMiningModel.Evaluate(fact.Tier, fact.Cards, coin, rack.Mode, health, current.Coins[coin].Pool, owner.ServerRoom.Benefits, fact.DoctorBody);
                var production = fact.CanRun ? ServerRoomMiningModel.Produce(capacity, coin, current.Network.D[coin], current.Coins[coin].Pool, 1m, 0m) : new ServerRoomMiningModel.Production();
                var fee = ServerRoomMiningModel.ElectricityCost(capacity.Watts, current.Network.ElectricityFactor);
                var row = Data(CoinName(ServerRoomState.CoinIds[coin]) + " · " + AlgorithmName(coin),
                    new[] { H("ui_vram"), H("ui_hash"), H("ui_watts"), H("ui_produced"), H("ui_reference"), H("ui_fee"), H("ui_net") },
                    VramMinimum(coin) + " GB", Number(capacity.EffectiveHash), Number(capacity.Watts), PriceNumber(production.ProducedCoin),
                    PriceNumber(production.ProducedCoin * current.Market.Prices[coin]), PriceNumber(fee), PriceNumber(production.ProducedCoin * current.Market.Prices[coin] - fee));
                rows.Add(row);
                var reason = capacity.CanRun && fact.CanRun ? H("capability_only") : H("unavailable_capability") + " · " +
                    (!fact.CanRun ? ReasonName("configuration") : string.Join(" / ", capacity.Cards.Select(card => card.Reason).Where(code => code.Length > 0).Distinct().Select(ReasonName)));
                rows.Add(Info(H("ui_status"), reason, capacity.CanRun && fact.CanRun ? WebMuted : BrowserTone.Error));
            }
            var selected = ServerRoomMiningModel.Evaluate(fact.Tier, fact.Cards, ServerRoomMarket.CoinIndex(rack.CoinId), rack.Mode, health,
                current.Coins[ServerRoomMarket.CoinIndex(rack.CoinId)].Pool, owner.ServerRoom.Benefits, fact.DoctorBody);
            for (var index = 0; index < fact.Cards.Count; index++)
            {
                var card = fact.Cards[index]; var capability = selected.Cards[index];
                var coprocessor = card.Identifier == ServerRoomMiningModel.ArrayCoprocessor;
                var status = capability.Reason.Length > 0 ? ReasonName(capability.Reason) :
                    coprocessor ? LanguageText.Get("serverroom.item.array_coprocessor_bonus") : H("card_eligible");
                var slot = card.SlotIndex + 1;
                rows.Add(Data(H("ui_card_detail"), new[] { H("ui_card"), H("ui_tier"), H("ui_vram_actual"), H("ui_nominal_hash"), H("ui_status") },
                    coprocessor ? slot + " · " + HardwareItemDefinitions.CoprocessorName() : slot.ToString(),
                    coprocessor ? "—" : "T" + card.Tier, card.VramGb + " GB", Number(capability.Hash), status));
            }
            ShowCards(rows, H("algorithm_disclaimer")); return;
        }
        var chosen = ServerRoomMiningModel.Evaluate(fact.Tier, fact.Cards, ServerRoomMarket.CoinIndex(rack.CoinId), rack.Mode, health, current.Coins[ServerRoomMarket.CoinIndex(rack.CoinId)].Pool, owner.ServerRoom.Benefits, fact.DoctorBody);
        var currentCoin = ServerRoomMarket.CoinIndex(rack.CoinId); var shown = plan?.Runs == true ? plan.Capacity : chosen;
        var incrementalFee = PlannedMachineFee(forecast.Plan, rack.RecordId, current.Network.ElectricityFactor);
        var reports = new List<ReportEntry> {
            Data(H("ui_settings"), new[] { H("ui_coin"), H("network_pool"), H("ui_mode"), H("ui_planned_mode") }, CoinName(rack.CoinId), PoolName(current.Coins[currentCoin].Pool), ModeName(rack.Mode), plan?.Runs == true ? ModeName(plan.Mode) : "—"),
            Data(H("ui_status"), new[] { H("ui_health"), H("ui_priority"), H("ui_reason") }, Number(health), (rack.Priority + 1).ToString(), rack.PoweredOn ? PlanReason(forecast, rack.RecordId) : M3("manual_stop")),
            Data(H("ui_night_estimate"), new[] { H("ui_hash"), H("ui_watts"), H("ui_reject"), H("ui_produced"), H("ui_fee"), H("ui_net") },
                Number(shown.EffectiveHash), Number(shown.Watts), Number(shown.RejectRate * 100m) + "%", PriceNumber(plan?.Runs == true ? plan.Production.ProducedCoin : 0m),
                PriceNumber(incrementalFee), PriceNumber((plan?.Runs == true ? plan.Production.ProducedCoin * current.Market.Prices[currentCoin] : 0m) - incrementalFee)),
            Info(H("ui_maintenance"), H("maintenance_terms", rack.RackIndex + 1, Number(health), ServerRoomEconomy.MaintenanceMaterials(fact.Tier),
                ServerRoomEconomy.MaintenanceFee(fact.Tier), Cash(), owner.Storage.State.Items.Count(record => WorkroomComponentParts.UsableMaterial(record, "common_electronic"))))
        };
        ShowCards(reports, H("machine_hint"), bottom: 230);
        for (var i = 0; i < 3; i++)
        {
            var value = i;
            Act(3 + i, ModeName(i), 16 + i * 192, 240, 180, () => Execute(() => owner.ServerRoom.Mode(rack.RecordId, value, rack.AutoDownshift)), i != 2 || health >= 30, rack.Mode == i);
            CompactWidget(hardcoreActions[3 + i], 12, true);
        }
        machineDownshiftCaption.gameObject.SetActive(true); machineDownshiftCaption.text = H("downshift", rack.AutoDownshift ? M3("on") : M3("off"));
        UiElements.Place(machineDownshift.Root, 20, 289, 36, 20); UiElements.Place(machineDownshiftCaption.gameObject, 64, 283, 330, 32);
        Bind(machineDownshift, "", true, () => Execute(() => owner.ServerRoom.Mode(rack.RecordId, rack.Mode, !rack.AutoDownshift)));
        StyleSwitch(machineDownshift, rack.AutoDownshift);
        Act(7, rack.PoweredOn ? M3("stop") : M3("run"), 400, 282, 180, () => Execute(() => owner.ServerRoom.Power(rack.RecordId, !rack.PoweredOn)), rack.PoweredOn || fact.CanRun);
        Act(8, H("priority_up"), 592, 240, 170, () => Execute(() => owner.ServerRoom.Priority(rack.RecordId, rack.Priority - 1)), rack.Priority > 0);
        Act(9, H("priority_down"), 774, 240, 172, () => Execute(() => owner.ServerRoom.Priority(rack.RecordId, rack.Priority + 1)), rack.Priority < 9);
        Act(10, H("coin_next", CoinName(ServerRoomState.CoinIds[(ServerRoomMarket.CoinIndex(rack.CoinId) + 1) % 5])), 592, 282, 354,
            () => Execute(() => owner.ServerRoom.MineCoin(rack.RecordId, ServerRoomState.CoinIds[(ServerRoomMarket.CoinIndex(rack.CoinId) + 1) % 5])));
        Act(11, H("network_pool"), 592, 330, 354, () => { networkCoin = ServerRoomMarket.CoinIndex(rack.CoinId); OpenHardcore(HardcorePage.Network); });
        Act(12, H("maintain", ServerRoomEconomy.MaintenanceMaterials(fact.Tier), ServerRoomEconomy.MaintenanceFee(fact.Tier)), 16, 330, 564,
            () => ShowConfirmation(H("maintenance_terms", rack.RackIndex + 1, Number(health), ServerRoomEconomy.MaintenanceMaterials(fact.Tier), ServerRoomEconomy.MaintenanceFee(fact.Tier),
                Cash(), owner.Storage.State.Items.Count(record => WorkroomComponentParts.UsableMaterial(record, "common_electronic"))), () => owner.ServerRoom.Maintain(rack.RecordId), brown: true), !rack.PoweredOn && health < 100);
        StyleWidget(hardcoreActions[12], WebBrown, BrowserTone.OnAccent);
    }
    private static string AlgorithmName(int coin) => H("algorithm_" + (coin == 2 ? 2 : coin == 1 || coin == 3 ? 1 : 0));
    private static int PlannedMachineFee(ServerRoomEconomy.OperatingPlan plan, string id, decimal electricity)
    {
        decimal watts = 0;
        foreach (var machine in plan.Machines)
        {
            if (!machine.Runs) continue;
            var before = ServerRoomMiningModel.ElectricityCost(watts, electricity); watts += machine.Capacity.Watts;
            if (machine.RecordId == id) return ServerRoomMiningModel.ElectricityCost(watts, electricity) - before;
        }
        return 0;
    }
    private static int VramMinimum(int coin) => ServerRoomMiningModel.MinimumVram(coin);
    private void RefreshHardcoreNetwork(ServerRoomState.Document current)
    {
        for (var i = 0; i < 5; i++)
        {
            var coin = i;
            Act(i, CoinName(ServerRoomState.CoinIds[i]), 16 + i * 188, 54, 176, () => { networkCoin = coin; reportPage = 0; RepaintHardcore(); }, selected: networkCoin == i);
            CompactWidget(hardcoreActions[i], 12, true);
        }
        var c = networkCoin; var network = current.Network; var coinState = current.Coins[c]; var today = network.Day ?? Today();
        var adjustment = ServerRoomNetworkModel.Adjustment(network, c);
        var old = current.Ledger.Days.FirstOrDefault(day => day.Date == today - 7);
        var trend = old == null ? H("history_insufficient") : H("network_trend", Number((network.N[c] / old.NetworkN[c] - 1m) * 100m), Number((network.D[c] / old.Difficulty[c] - 1m) * 100m));
        var configured = current.Racks.Where(r => r.Kind == "mining" && r.CoinId == coinState.Id).ToArray();
        var rows = new List<ReportEntry> {
            Metrics(new[] { H("ui_reference_price"), H("ui_difficulty"), H("ui_network_hash") }, PriceNumber(current.Market.Prices[c]), PriceNumber(network.D[c]), PriceNumber(network.N[c])),
            Data(CoinName(coinState.Id), new[] { H("ui_algorithm"), H("ui_vram") }, AlgorithmName(c), VramMinimum(c) + " GB"),
            Data(H("ui_adjustment"), new[] { H("ui_days_until"), H("ui_period"), H("ui_lower"), H("ui_upper") },
                adjustment.Days.ToString(), adjustment.Period.ToString(),
                PriceNumber(adjustment.Lower), PriceNumber(adjustment.Upper)),
            Info(H("ui_trend"), trend),
            Data(H("network_pool"), new[] { H("ui_current_pool"), H("ui_next_pool") }, PoolName(coinState.Pool), PoolName(coinState.NextPool)),
            Info(H("network_pool"), H("network_pool_explain")),
            Info(H("ui_configured"), H("network_configured", configured.Length, string.Join("、", configured.Select(r => (r.RackIndex + 1).ToString("00"))))),
            Info(H("ui_electricity"), H("electricity", Number(network.ElectricityFactor), network.ElectricityDaysRemaining,
                network.ElectricityNextDuration > 0 ? H("electricity_announced", Number(network.ElectricityNextFactor), network.ElectricityNextDuration) : H("electricity_unannounced")))
        };
        ShowCards(rows, H("network_disclaimer"));
        Act(5, H("pool_next", PoolName(0)), 492, 380, 222, () => Execute(() => owner.ServerRoom.Pool(coinState.Id, 0)), selected: coinState.NextPool == 0);
        Act(6, H("pool_next", PoolName(1)), 726, 380, 220, () => Execute(() => owner.ServerRoom.Pool(coinState.Id, 1)), selected: coinState.NextPool == 1);
    }

    private void RefreshHardcorePolicy(ServerRoomState.Document current)
    {
        policyDraft ??= ReadPolicyDraft(current.AutoSale);
        for (var i = 0; i < 3; i++)
        {
            var kind = i;
            Act(i, H("policy_" + i), 20 + i * 250, 54, 238, () => { ClearHardcoreFocus(); policyDraft.Kind = kind; policyDraft.Dirty = true; RepaintHardcore(); }, selected: policyDraft.Kind == i);
            CompactWidget(hardcoreActions[i], 12, true);
        }
        var ratio = policyDraft.Kind == 2; var selling = policyDraft.Kind != 0;
        if (ratio)
        {
            Act(3, H("percent", policyDraft.Percent), 20, 99, 220, null, false);
            Act(4, "−10%", 252, 99, 102, () => { policyDraft.Percent -= 10; policyDraft.Dirty = true; RepaintHardcore(); }, policyDraft.Percent > 0);
            Act(5, "+10%", 366, 99, 102, () => { policyDraft.Percent += 10; policyDraft.Dirty = true; RepaintHardcore(); }, policyDraft.Percent < 100);
        }
        hardcoreBody.gameObject.SetActive(true); hardcoreBody.fontSize = 16; hardcoreBody.text = PolicyHint(policyDraft.Kind, current);
        UiElements.Place(hardcoreBody.gameObject, ratio ? 490 : 20, 96, ratio ? 456 : 926, selling ? 40 : 200);
        SetBrowserTone(hardcoreBody, WebMuted);
        policyTable.SetActive(selling); policyRows.SetActive(selling); policyDraftBar.SetActive(true);
        updatingHardcoreInputs = true;
        try
        {
            for (var i = 0; i < 5; i++)
            {
                var row = i; var index = policyDraft.Order[i];
                policyCoinLabels[i].text = (i + 1) + ". " + CoinName(ServerRoomState.CoinIds[index]);
                Bind(policyUp[i], "↑", i > 0, () => MovePolicyCoin(row, -1));
                Bind(policyDown[i], "↓", i < 4, () => MovePolicyCoin(row, 1));
                minimumInputs[i].text = policyDraft.Minimum[index];
                ValidateMinimum(i);
            }
        }
        finally { updatingHardcoreInputs = false; }
        Bind(policyApply, H("apply_draft"), true, () =>
        {
            if (!ReadPolicy(out var policy, out var invalidCoin))
            {
                Present(null, new InvalidOperationException(H("minimum_invalid", CoinName(ServerRoomState.CoinIds[invalidCoin]))));
                return;
            }
            var terms = PolicyTerms(policy, current);
            ShowConfirmation(terms, () => { RequireApplied(owner.ServerRoom.AutoSale(policy)); policyDraft = ReadPolicyDraft(policy); });
        });
        Bind(policyReload, H("reload_draft"), true, () => ShowConfirmation(H("reload_terms"), () => { policyDraft = ReadPolicyDraft(owner.ServerRoom.Current.AutoSale); }));
        Bind(policyHelp, H("policy_help"), true, () => { guidePage = 2; OpenHardcore(HardcorePage.Guide); });
        StyleWidget(policyApply, WebBlue, BrowserTone.OnAccent); StyleWidget(policyReload); StyleWidget(policyHelp);
        RefreshPolicyDraftStrip();
    }
    private string PolicyHint(int kind, ServerRoomState.Document current) => kind switch
    {
        0 => H("policy_keep_hint"),
        1 => H("policy_budget_hint", PriceNumber(ServerRoomEconomy.ForecastBudget(current, ViewFacts(current).Machines, owner.ServerRoom.Benefits))),
        _ => H("policy_ratio_hint")
    };
    private string PolicyTerms(ServerRoomState.AutoSalePolicy policy, ServerRoomState.Document current)
    {
        var terms = H("policy_terms_mode", H("policy_" + policy.Kind)) + "\n" + PolicyHint(policy.Kind, current);
        if (policy.Kind == 0) return terms;
        if (policy.Kind == 2) terms += "\n" + H("percent", policy.Percent);
        return terms + "\n" + H("ui_sale_order") + "：" + string.Join(" → ", policy.CoinOrder.Select(i => CoinName(ServerRoomState.CoinIds[i]))) +
            "\n" + H("ui_minimum_net") + "：\n" + string.Join(" / ", Enumerable.Range(0, 5).Select(i => CoinName(ServerRoomState.CoinIds[i]) + " ≥" + ServerRoomPolicyDraft.FormatMinimum(policy.MinimumNetPrices[i]) + "C")) +
            "\n" + H("policy_sale_rules");
    }
    private void RefreshPolicyDraftStrip()
    {
        if (policyDraft == null) return;
        var current = owner.ServerRoom.Current;
        var edge = policyDraftBar.transform.Find("Border");
        if (edge != null) SetBrowserTone(edge.GetComponent<Image>(), policyDraft.Dirty ? WebBrown : WebLine);
        SetBrowserTone(policyDraftBar.GetComponent<Image>(), policyDraft.Dirty ? BrowserTone.CatalogSelected : WebPaper);
        hardcoreFoot.text = policyDraft.Dirty ? H("policy_pending", H("policy_" + current.AutoSale.Kind), H("policy_" + policyDraft.Kind)) : H("policy_current", H("policy_" + current.AutoSale.Kind));
        SetBrowserTone(hardcoreFoot, policyDraft.Dirty ? WebBrown : WebMuted);
    }
    private void ValidateMinimum(int row)
    {
        var index = policyDraft.Order[row];
        var valid = policyDraft.ValidMinimum(index, out _);
        minimumErrors[row].text = valid ? "" : H("minimum_invalid", CoinName(ServerRoomState.CoinIds[index]));
        var edge = minimumInputs[row].transform.Find("Border");
        if (edge != null) SetBrowserTone(edge.GetComponent<Image>(), valid ? WebLine : BrowserTone.Error);
    }
    private void MovePolicyCoin(int row, int delta)
    {
        policyDraft.Move(row, delta); RepaintHardcore();
    }
    private void RefreshHardcoreLedger(ServerRoomState.Document current)
    {
        var windows = new[] { "ledger_total", "ledger_today", "ledger_week", "ledger_month", "ledger_day" };
        for (var i = 0; i < windows.Length; i++)
        {
            var choice = i;
            Act(i, H(windows[i]), 20 + i * 188, 54, 176, () => { ledgerWindow = choice; reportPage = 0; RepaintHardcore(); }, selected: ledgerWindow == i);
            CompactWidget(hardcoreActions[i], 12, true);
        }
        var days = current.Ledger.Days.OrderByDescending(day => day.Date).ToArray();
        var selected = ServerRoomReportDisplay.SelectLedger(
            days.Select(day => new ServerRoomReportDisplay.Day(day.Date, ServerRoomViewFacts.Map(day.Amount))),
            ServerRoomViewFacts.Map(current.Ledger.Total), ledgerWindow, current.Network.Day ?? Today(), ledgerDay);
        ledgerDay = selected.DayIndex;
        var amount = selected.Amount;
        var selectedDates = new HashSet<int>(selected.Dates);
        var entries = days.Where(day => selectedDates.Contains(day.Date)).ToArray();
        var rows = new List<ReportEntry>();
        if (ledgerTab == 0)
        {
            rows.Add(Metrics(new[] { H("ui_cash_delta"), H("ui_mining_sale"), H("ui_trading_sale"), H("ui_buy_cash") },
                PriceNumber(amount.CashDelta), PriceNumber(amount.MiningSaleCash), PriceNumber(amount.TradingSaleCash), PriceNumber(amount.BuyCash)));
            rows.Add(Data(H("ui_expenses"), new[] { H("ui_electricity_fee"), H("ui_maintenance_fee"), H("ui_materials"), H("ui_investment") },
                PriceNumber(amount.ElectricityCash), PriceNumber(amount.MaintenanceCash), Number(amount.MaintenanceMaterials), PriceNumber(amount.InvestmentCash)));
            rows.Add(Data(H("ui_rent"), new[] { H("ui_advance"), H("ui_rent_earned"), H("ui_lease_fee"), H("ui_lease_rounding") },
                PriceNumber(amount.LeaseAdvanceCash), PriceNumber(amount.RentEarned), PriceNumber(amount.LeaseFeesEarned), PriceNumber(amount.LeaseRoundingEarned)));
            rows.Add(Data(H("ui_trade_costs"), new[] { H("ui_trading_fees"), H("ui_realized"), H("ui_unearned_rent") },
                PriceNumber(amount.TradingFees), PriceNumber(amount.TradingRealized), PriceNumber(ServerRoomEconomy.UnearnedRent(current))));
            rows.Add(Info(H("ui_accounting_scope"), H("ui_fee_included")));
            rows.Add(Info(H("ui_accounting_scope"), H("investment_unknown")));
        }
        else if (ledgerTab == 1)
        {
            for (var i = 0; i < 5; i++)
                rows.Add(Data(CoinName(ServerRoomState.CoinIds[i]), new[] { H("ui_produced_actual"), H("ui_pool_fee"), H("ui_bought"), H("ui_sold_bought"), H("ui_sold_mined"), H("ui_bought_balance"), H("ui_mined_balance") },
                    PriceNumber(amount.ProducedCoins[i]), PriceNumber(amount.PoolFees[i]), PriceNumber(amount.BoughtMicro[i] / 1000000m), PriceNumber(amount.SoldBoughtMicro[i] / 1000000m),
                    PriceNumber(amount.SoldMinedMicro[i] / 1000000m), Quantity(current.Coins[i].BoughtMicro), Quantity(current.Coins[i].MinedMicro)));
            rows.Add(Info(H("ui_accounting_scope"), H("ledger_source_help")));
        }
        else
        {
            foreach (var day in entries)
            {
                if (day.ProductionFromDay != null) rows.Add(Data(H("ui_production_date"), new[] { H("ui_date"), H("ui_from_day"), H("ui_watts"), H("ui_electricity") },
                    day.Date.ToString(), day.ProductionFromDay.ToString(), Number(day.MiningWatts), Number(day.ElectricityFactor)));
                foreach (var note in day.Notices) rows.Add(Data(H("ui_event"), new[] { H("ui_date"), H("ui_reason") }, day.Date.ToString(), LedgerNotice(current, note)));
            }
            if (rows.Count == 0) rows.Add(Info("", H("ledger_no_notice"), WebMuted));
        }
        if (entries.Length == 0 && ledgerWindow != 0) rows.Insert(0, Info("", H("ui_no_data"), WebMuted));
        ShowCards(rows, H("ledger_retention", days.Length, ledgerWindow == 4 && days.Length > 0 ? days[ledgerDay].Date.ToString() : H(windows[ledgerWindow])), top: 145);
        for (var i = 0; i < 3; i++)
        {
            var tab = i;
            Act(5 + i, H("ledger_tab_" + i), 20 + i * 188, 99, 176, () => { ledgerTab = tab; reportPage = 0; RepaintHardcore(); }, selected: ledgerTab == i);
            CompactWidget(hardcoreActions[5 + i], 12, true);
        }
        if (ledgerWindow == 4)
        {
            Act(8, H("older_day"), 596, 99, 170, () => { ledgerDay++; reportPage = 0; RepaintHardcore(); }, ledgerDay + 1 < days.Length);
            Act(9, H("newer_day"), 778, 99, 178, () => { ledgerDay--; reportPage = 0; RepaintHardcore(); }, ledgerDay > 0);
        }
    }
    private static string LedgerNotice(ServerRoomState.Document current, string note)
    {
        var split = note.LastIndexOf(':'); if (split < 0) return note;
        var owner = note[..split]; var code = note[(split + 1)..];
        var coin = ServerRoomState.CoinIds.ToList().IndexOf(owner);
        var rack = current.Racks.FirstOrDefault(r => r.RecordId == owner);
        var label = coin >= 0 ? CoinName(owner) : rack != null ? H("rack_number", rack.RackIndex + 1) : H("former_machine");
        return label + "：" + ReasonName(code);
    }

    private void ShowTradeLimit(bool buy, long maximum)
    {
        if (maximum <= 0) { Present(null, new InvalidOperationException(H("no_trade_capacity"))); return; }
        ShowConfirmation(H("fill_maximum_terms", buy ? M3("buy") : M3("sell"), Quantity(maximum)), () => FillTradeMaximum(maximum));
    }
    private void RefreshHardcoreTrade(ServerRoomState.Document current)
    {
        var wallet = current.Coins[selectedCoin];
        if (!owner.ServerRoom.TryMaximumTrade(wallet.Id, true, out var buyMax) ||
            !owner.ServerRoom.TryMaximumTrade(wallet.Id, false, out var sellMax)) { SuspendRead(); return; }
        hardcoreTitle.text = H("trade") + " · " + CoinName(wallet.Id);
        var rows = new List<ReportEntry> {
            Metrics(new[] { H("ui_reference_price"), H("ui_daily_depth"), H("ui_daily_net") }, PriceNumber(current.Market.Prices[selectedCoin]), ServerRoomTradeMath.Depth(selectedCoin).ToString(), Quantity(wallet.DailyNetMicro)),
            Data(H("ui_wallet"), new[] { H("ui_holdings"), H("ui_reference"), H("fill_buy_max"), H("fill_sell_max") },
                Quantity(wallet.MicroUnits), PriceNumber(wallet.MicroUnits / 1000000m * current.Market.Prices[selectedCoin]), Quantity(buyMax), Quantity(sellMax))
        };
        if (sellMax > 0)
        {
            if (!owner.ServerRoom.TryTradeQuote(wallet.Id, sellMax, false, out var sell)) { SuspendRead(); return; }
            rows.Add(Data(H("ui_sell_maximum"), new[] { H("ui_quantity"), H("ui_value"), H("ui_trading_fees"), H("ui_cash_receipt"), H("ui_net_average") },
                Quantity(sellMax), PriceNumber(sell.Value), PriceNumber(sell.Fee), PriceNumber(sell.CashDelta), PriceNumber(sell.CashDelta / sell.Quantity)));
        }
        var validInput = ReadTradeInput(out var units, out var inputError);
        if (!validInput) rows.Add(Info(H("ui_quote"), H("trade_input_error", inputError), BrowserTone.Error));
        if (validInput)
        {
            foreach (var buy in new[] { true, false })
            {
                if (units > (buy ? buyMax : sellMax)) { rows.Add(Info(buy ? M3("buy") : M3("sell"), H(buy ? "buy_limit" : "sell_limit", Quantity(buy ? buyMax : sellMax)), BrowserTone.Error)); continue; }
                if (!owner.ServerRoom.TryTradeQuote(wallet.Id, units, buy, out var quote)) { SuspendRead(); return; }
                if (quote.CashDelta == 0) { rows.Add(Info(M3("sell"), LanguageText.Get("serverroom.trade.minimum_proceeds"), BrowserTone.Error)); continue; }
                rows.Add(Data(buy ? M3("buy") : M3("sell"), new[] { H("ui_quantity"), H("ui_average"), H("ui_slippage"), H("ui_fee_rate"), H("ui_trading_fees"), H(buy ? "ui_cash_payment" : "ui_cash_receipt") },
                    Quantity(units), PriceNumber(quote.Value / quote.Quantity), Number(ServerRoomDisplay.Slippage(quote.Value, quote.Quantity, quote.Price)) + "%",
                    Number(quote.FeeRate * 100m) + "%", PriceNumber(quote.Fee), PriceNumber(Math.Abs(quote.CashDelta))));
            }
        }
        rows.Add(Info(H("ui_limits_rounding"), H("trade_depth_help")));
        ShowCards(rows, H("trade_rounding"));
        Act(0, H("fill_buy_max"), 16, 54, 270, () => { browserTradeBuy = true; FillTradeMaximum(buyMax); SetPage(2); }, buyMax > 0);
        Act(1, H("fill_sell_max"), 298, 54, 270, () => { browserTradeBuy = false; FillTradeMaximum(sellMax); SetPage(2); }, sellMax > 0);
        Act(2, H("autosale"), 580, 54, 180, () => OpenHardcore(HardcorePage.AutoSale));
    }
    private void RefreshHardcoreGuide()
    {
        var titles = new[] { "guide_safety", "guide_operations", "guide_policy" };
        guidePage = Math.Clamp(guidePage, 0, titles.Length - 1);
        for (var i = 0; i < 3; i++)
        {
            var page = i;
            Act(i, H(titles[i]), 16 + i * 250, 54, 238, () => { guidePage = page; reportPage = 0; RepaintHardcore(); }, selected: guidePage == i);
            CompactWidget(hardcoreActions[i], 12, true);
        }
        ShowCards(new[] { Info(H(titles[guidePage]), H("guide_body_" + guidePage)) }, H("guide_manual"));

    }
    private void RefreshHardcoreHardware()
    {
        var rows = new List<ReportEntry> { Info(H("ui_sample_scope"), H("hardware_explain")) };
        var graphics = ComponentCatalog.All.Single(type => type.Tag == ComponentCatalog.GpuTag);
        for (var tier = 1; tier <= 5; tier++)
        foreach (var model in ComponentCatalog.ModelsFor(graphics, tier))
        {
            var profile = model.Gpu;
            var vram = profile.StandardMemoryGB;
            var cards = new[] { new ServerRoomMiningModel.Card
                { Tier = tier, VramGb = vram, Intact = true, Identifier = model.IntactId, OrdinaryProfile = profile } };
            var capacities = new[] { 0, 1, 2 }.Select(c => ServerRoomMiningModel.Evaluate(tier, cards, c, 1, 100)).ToArray();
            rows.Add(Data(ComponentItemText.Name(ComponentCatalog.Find(model.IntactId)),
                new[] { H("ui_vram_actual"), AlgorithmName(0), AlgorithmName(1), AlgorithmName(2) },
                vram + " GB", capacities[0].CanRun ? Number(capacities[0].NominalHash) : "—",
                capacities[1].CanRun ? Number(capacities[1].NominalHash) : "—",
                capacities[2].CanRun ? Number(capacities[2].NominalHash) : "—"));
        }
        ShowCards(rows, H("hardware_disclaimer"));
    }
    private void ReleaseHardcoreReferences()
    {
        hardcoreRoot = policyRows = null; hardcoreTitle = hardcoreBody = hardcoreFoot = null;
        overviewMore = tradeDetails = tradeAutoSale = null;
        hardcoreLinks.Clear(); hardcoreActions.Clear(); minimumInputs.Clear(); policyCoinLabels.Clear(); policyUp.Clear(); policyDown.Clear();
        policyDraft = null; hardcorePage = HardcorePage.None;
        reportVisuals.Clear(); minimumErrors.Clear(); machineDownshift = null; machineDownshiftCaption = null;
        policyTable = policyDraftBar = null; policyApply = policyReload = policyHelp = null;
    }
}
