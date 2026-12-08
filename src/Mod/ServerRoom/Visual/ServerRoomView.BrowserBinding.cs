#nullable disable
using System;
using static PCExpansion.ServerRoomDisplay;
using Forecast = PCExpansion.ServerRoomEconomy.Forecast;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

using BrowserTone = PCExpansion.ServerRoomBrowserPalette.Tone;

namespace PCExpansion;

internal sealed partial class ServerRoomView
{
    private void NavigateBrowser(ServerRoomBrowserNavigation.Route route) =>
        ApplyBrowserRoute(browserNavigation.Navigate(route));

    private void ApplyBrowserRoute(ServerRoomBrowserNavigation.Route route)
    {
        CancelConfirmation();
        SaveTradeInput(); ClearFocus(); CloseBrowserMenus(); browserMinimized = false;
        HideChartMarkerTip();
        hardcorePage = HardcorePage.None;
        switch (route.Kind)
        {
            case ServerRoomBrowserNavigation.Page.Materials:
            case ServerRoomBrowserNavigation.Page.Dies:
            case ServerRoomBrowserNavigation.Page.Blueprints:
                mode = PanelMode.Production;
                selectedRack = -1; break;
            case ServerRoomBrowserNavigation.Page.Catalog:
                mode = PanelMode.Catalog;
                catalogKind = route.Parameter == 0 ? "machines" : route.Parameter == 1 ? "components" : route.Parameter == 2 ? "equipment" : "directed";
                selectedRack = -1; break;
            case ServerRoomBrowserNavigation.Page.Rack:
                if (selectedRack != route.Parameter) { sourcePage = installedPage = 0; partKind = "cpu"; }
                mode = PanelMode.Rack; selectedRack = route.Parameter; break;
            default:
                mode = PanelMode.Computer; selectedRack = -1;
                selectedPage = route.Kind switch {
                    ServerRoomBrowserNavigation.Page.Mining => 1,
                    ServerRoomBrowserNavigation.Page.Trading => 2,
                    ServerRoomBrowserNavigation.Page.Operation => 3, _ => 0
                };
                if (selectedPage == 2) { selectedCoin = route.Parameter; RestoreTradeInput(); }
                break;
        }
        hardcorePage = route.Kind switch {
            ServerRoomBrowserNavigation.Page.Forecast => HardcorePage.Forecast,
            ServerRoomBrowserNavigation.Page.Machine => HardcorePage.Machine,
            ServerRoomBrowserNavigation.Page.Network => HardcorePage.Network,
            ServerRoomBrowserNavigation.Page.AutoSale => HardcorePage.AutoSale,
            ServerRoomBrowserNavigation.Page.Ledger => HardcorePage.Ledger,
            ServerRoomBrowserNavigation.Page.Guide => HardcorePage.Guide,
            ServerRoomBrowserNavigation.Page.TradeDetails => HardcorePage.Trade,
            ServerRoomBrowserNavigation.Page.HardwarePerformance => HardcorePage.Hardware,
            _ => HardcorePage.None
        };
        if (hardcorePage == HardcorePage.Machine) machineRecord = owner.ServerRoom.Current?.Racks.FirstOrDefault(r => r.RackIndex == route.Parameter)?.RecordId ?? "";
        if (hardcorePage == HardcorePage.Network) networkCoin = route.Parameter;
        if (hardcorePage == HardcorePage.Guide) guidePage = route.Parameter;
        if (hardcorePage == HardcorePage.Trade) { selectedPage = 2; selectedCoin = route.Parameter; RestoreTradeInput(); }
        notice = ""; noticeIsError = false; renderedRevision = null;
        RefreshContent(); SyncInteraction();
    }

    private int ProductionPageNumber => mode != PanelMode.Production ? -1 :
        browserNavigation.Current.Kind == ServerRoomBrowserNavigation.Page.Blueprints ? 5 : browserNavigation.Site;

    private void SelectBrowserSite(int site)
    {
        if (browserMinimized && site == browserNavigation.Site && browserNavigation.OpenedSites.Contains(site))
        {
            browserMinimized = false;
            RefreshContent(); SyncInteraction();
            return;
        }
        ApplyBrowserRoute(browserNavigation.SelectSite(site));
    }

    private void MinimizeBrowser()
    {
        SaveTradeInput(); ClearFocus(); CloseBrowserMenus(); HideChartMarkerTip(); browserMinimized = true;
        RefreshContent(); SyncInteraction();
    }

    private void OpenBrowserCatalog() => NavigateBrowser(new ServerRoomBrowserNavigation.Route(
        ServerRoomBrowserNavigation.Page.Catalog, catalogKind == "machines" ? 0 : catalogKind == "components" ? 1 : catalogKind == "equipment" ? 2 : 3));

    private void RefreshBrowserShell(ServerRoomState.Document current, bool navigationOnly = false)
    {
        var site = browserNavigation.Site;
        var names = new[] { Web("management"), Web("market"), Web("catalog"),
            LanguageText.Get("production.web.materials"), LanguageText.Get("production.web.dies"), LanguageText.Get("production.web.blueprints") };
        for (var i = 0; i < names.Length; i++)
        {
            var target = i;
            var index = browserNavigation.OpenedSites.IndexOf(i);
            if (index >= 0)
            {
                var width = Math.Min(198, 1014 / browserNavigation.OpenedSites.Count - 4);
                UiElements.Place(browserSites[i].Root, 8 + index * (width + 4), 4, width, 32);
                UiElements.Place(browserSites[i].Label.gameObject, 34, 0, width - 42, 32);
                browserSites[i].Label.overflowMode = TextOverflowModes.Ellipsis;
                browserSites[i].Label.enableAutoSizing = true;
                browserSites[i].Label.fontSizeMin = 9;
                browserSites[i].Label.fontSizeMax = 14;
            }
            Bind(browserSites[i], names[i], true, () => SelectBrowserSite(target), index >= 0);
            StyleWidget(browserSites[i], i == site ? WebPaper : BrowserTone.Tabs);
            Bind(desktopSites[i], names[i], true, () => SelectBrowserSite(target));
            StyleWidget(desktopSites[i], BrowserTone.Desktop, BrowserTone.TaskInk);
            Bind(taskbarSites[i], "", true, () => SelectBrowserSite(target));
            StyleWidget(taskbarSites[i], !browserMinimized && i == site ? BrowserTone.TaskSelected : BrowserTone.Taskbar);
        }
        Bind(browserBack, "", browserNavigation.CanGoBack, () => ApplyBrowserRoute(browserNavigation.Back()));
        Bind(browserForward, "", browserNavigation.CanGoForward, () => ApplyBrowserRoute(browserNavigation.Forward()));
        Bind(browserRefresh, "", true, () =>
        {
            ClearFocus(); CloseBrowserMenus(); renderedRevision = null;
            notice = Web("refreshed"); noticeIsError = false; RefreshContent(); SyncInteraction();
        });
        Bind(browserHome, "", true, () => SetPage(0));
        Bind(browserTheme, Web("theme", ServerRoomBrowserTheme.Name), true, CycleBrowserTheme);
        StyleWidget(browserTheme, BrowserTone.Tabs);
        browserTheme.Root.SetActive(!browserMinimized);
        Bind(browserMinimize, "—", true, MinimizeBrowser);
        taskbarExit.Root.SetActive(browserMinimized);
        Bind(taskbarExit, Web("exit"), true, ClosePanels);
        StyleWidget(browserBack); StyleWidget(browserForward); StyleWidget(browserRefresh); StyleWidget(browserHome);
        StyleWidget(browserMinimize, BrowserTone.Tabs);
        StyleWidget(taskbarExit, BrowserTone.Taskbar, BrowserTone.TaskInk);
        browserFrame.SetActive(!browserMinimized); browserDesktop.SetActive(browserMinimized);
        if (browserMinimized)
        {
            var day = Today();
            taskbarDay.text = Web("day", day < 0 ? "—" : day.ToString());
            return;
        }
        var managementPages = new[] { 0, 1, 3 };
        var linkNames = new[] { Web("overview"), Web("mining"), Web("operation") };
        for (var i = 0; i < managementLinks.Count; i++)
        {
            var page = managementPages[i];
            Bind(managementLinks[i], linkNames[i], true, () => SetPage(page));
            StyleWidget(managementLinks[i], mode == PanelMode.Computer && hardcorePage == HardcorePage.None && selectedPage == page ? WebSelected : BrowserTone.Sidebar,
                mode == PanelMode.Computer && hardcorePage == HardcorePage.None && selectedPage == page ? WebBlue : WebMuted);
        }
        tabs.SetActive(true);
        browserSidebar.SetActive(mode == PanelMode.Computer && selectedPage != 2 && site == 0);
        browserCatalog.SetActive(mode == PanelMode.Catalog);
        SetProductionBrowserPage(ProductionPageNumber);
        if (mode == PanelMode.Catalog && (!owner.ServerRoom.Ready || current == null)) catalogSummary.text = M2("order_unavailable");
        browserRack.SetActive(mode == PanelMode.Rack || mode == PanelMode.Computer &&
            (!owner.ServerRoom.Ready || current == null || !current.Enabled));
        panelTitle.text = mode == PanelMode.Rack ? Text("slot_title", selectedRack + 1) : site switch
        {
            3 => LanguageText.Get("production.supply.materials_page"),
            4 => LanguageText.Get("production.supply.dies_page"),
            5 => LanguageText.Get("production.supply.blueprints_page"),
            _ => names[site]
        };
        SetBrowserTone(panelTitle, site == 2 ? WebBrown : WebBlue);
        var today = Today() < 0 ? "—" : Today().ToString();
        browserDay.text = site == 1 ? Web("quote_day", current?.Market.QuoteDay?.ToString() ?? "—", today) : Web("day", today);
        taskbarDay.text = Web("day", today);
        browserAddress.text = mode switch {
            PanelMode.Rack => "room.pce.test/slot/" + (selectedRack + 1).ToString("00"),
            PanelMode.Catalog => "luoxi.pce.test/reservations/" + catalogKind,
            PanelMode.Production => ProductionPageNumber switch { 3 => "materials.pce.test/orders", 4 => "chips.pce.test/orders", _ => "share.pce.test/blueprints" },
            _ => selectedPage switch {
                1 => "room.pce.test/mining", 2 => "exchange.pce.test/spot/" + ServerRoomState.CoinIds[selectedCoin],
                3 => "room.pce.test/operation", _ => "room.pce.test/overview"
            }
        };
        RefreshHardcoreNavigation();
        LayoutBrowserManagementNavigation();
        if (!navigationOnly)
        {
            RefreshBrowserCoinMenu(current);
            RefreshBrowserCoinArtwork(current);
            if (mode == PanelMode.Computer && selectedPage == 2 && hardcorePage == HardcorePage.None)
                RefreshBrowserChartDecor(current);
        }
    }

    private void LayoutBrowserManagementNavigation()
    {
        // Overview keeps its adopted coordinates; the remaining management pages now use the same sidebar.
        const int width = 158;
        UiElements.Place(browserSidebar, 0, 0, width, 464);
        UiElements.Place(overviewPage, 158, 0, 962, 464);
        var divider = browserSidebar.transform.Find("Divider");
        if (divider != null) UiElements.Place(divider.gameObject, width - 1, 0, 1, 464);
        for (var i = 0; i < managementLinks.Count + hardcoreLinks.Count; i++)
        {
            var link = i < managementLinks.Count ? managementLinks[i] : hardcoreLinks[i - managementLinks.Count];
            UiElements.Place(link.Root, 9, 12 + i * 40, width - 18, 32);
            UiElements.Place(link.Label.gameObject, 4, 0, width - 26, 32);
            link.Label.fontSize = 12.5f; link.Label.fontStyle = FontStyles.Normal;
            UiSurfaceAssets.Fill(link.Root.GetComponent<Image>(), 7);
        }
        UiElements.Place(managementHint.gameObject, 12, 346, width - 24, 100);
    }

    private void RefreshBrowserOverview(ServerRoomState.Document current, Forecast forecast)
    {
        overviewValues[0].text = Web("cash_unit", Cash());
        overviewValues[1].text = Web("cash_unit", forecast.Demand);
        overviewValues[2].text = forecast.Plan.Machines.Count(m => m.Runs) + " / " + forecast.Stopped.Count;
        overviewValues[3].text = current.Market.Initialized ? Web("cash_unit", PriceNumber(ServerRoomDisplay.ReferenceNet(current.Market.Prices, forecast.Produced, forecast.Payable))) : "—";
        var early = ServerRoomState.UnlockedSlots(current) < 5;
        overviewRightTitle.text = early ? H("forecast") : Web("cabinet_right");
        UiElements.Place(overviewNote.gameObject, early ? 502 : 16, early ? 203 : 419, early ? 426 : 930, early ? 175 : 43);
        overviewNote.fontSize = early ? 14 : 11;
        overviewNote.text = H("overview_note", forecast.Payable, current.Leases.Count, Number(forecast.Plan.DeviceWatts * 1.15m),
            ServerRoomEconomy.PowerLimit(current, owner.ServerRoom.Benefits), Number(forecast.Plan.DeviceWatts), ServerRoomEconomy.HeatLimit(current, owner.ServerRoom.Benefits));
    }

    private void RefreshBrowserOverviewRow(int index, ServerRoomState.Document current, ServerRoomState.RackReference reference,
        ServerRoomEconomy.MachineFact fact, Forecast forecast)
    {
        var locked = index >= ServerRoomState.UnlockedSlots(current);
        var lease = reference == null ? null : current.Leases.FirstOrDefault(l => l.RecordId == reference.RecordId);
        var record = reference == null ? null : owner.Storage.State.FindRack(index);
        var name = record != null && ServerRoomMachine.TryDefinition(record.Item.Identifier, out var definition) ? MachineName(definition) :
            reference == null ? "" : M2(reference.Kind);
        overviewNames[index].text = locked ? LanguageText.Get("serverroom.overview.locked_count", 10 - index) : reference == null ? Web("empty") : name;
        overviewDetails[index].text = locked ? Web("product_locked") : reference == null ? M2("body_sources") :
            lease != null ? Web("row_lease", lease.RemainingDays, lease.DueDay) :
            reference.Kind == "mining" ? H("row_detail", CoinName(reference.CoinId), ModeName(reference.Mode), Number(ServerRoomEconomy.Health(current, reference.UniqueId))) : H("server_idle");
        overviewStates[index].text = locked ? Web("locked") : reference == null ? Web("empty") :
            lease != null ? M3("leased") : !fact.CanRun ? M3("cannot_run") : !reference.PoweredOn ? M3("manual_stop") :
            PlanReason(forecast, reference.RecordId);
        SetBrowserTone(overviewNames[index], locked ? WebMuted : WebBlue);
        var marker = overviewMarkers[index];
        var state = RackVisualState(locked, reference, lease != null, fact, forecast);
        marker.sprite = ServerRoomStatusArt.SpriteFor(state);
        marker.type = Image.Type.Simple;
        var tone = state switch {
            ServerRoomStatusArt.State.Running => BrowserTone.Loss,
            ServerRoomStatusArt.State.Stopped => BrowserTone.Gain,
            ServerRoomStatusArt.State.Leased => WebBrown, _ => WebMuted
        };
        SetBrowserTone(marker, tone);
        SetBrowserTone(overviewStates[index], tone);
        SetBrowserTone(overviewPills[index], state == ServerRoomStatusArt.State.Leased ? BrowserTone.CatalogSelected : BrowserTone.Subtle);
        overviewHoles[index].SetActive(false);
        StyleWidget(overviewCards[index], WebPaper);
    }

    private void RefreshBrowserWallet(ServerRoomState.Document current, ServerRoomState.Coin wallet, decimal price, string average)
    {
        for (var i = 0; i < coinTabs.Count; i++)
        {
            coinTabs[i].Label.text = CoinName(ServerRoomState.CoinIds[i]);
            coinListPrices[i].text = current.Market.Initialized ? Web("cash_unit", PriceNumber(current.Market.Prices[i])) : "—";
            var history = current.Market.History;
            if (current.Market.Initialized && history.Count >= 2 && history[^2].Prices[i] > 0)
            {
                var change = ServerRoomDisplay.ChangePercent(current.Market.Prices[i], history[^2].Prices[i]);
                coinListChanges[i].text = Web("change", change > 0 ? "+" : "", Number(change));
                SetBrowserTone(coinListChanges[i], change > 0 ? BrowserTone.Gain : change < 0 ? BrowserTone.Loss : WebMuted);
            }
            else { coinListChanges[i].text = Web("no_change"); SetBrowserTone(coinListChanges[i], WebMuted); }
        }
        chartCoinTitle.text = CoinName(wallet.Id) + " · " + Web("history");
        tradingSummary.text = Web("cash_unit", PriceNumber(price));
        if (current.Market.History.Count >= 2 && current.Market.History[^2].Prices[selectedCoin] > 0)
        {
            var previous = current.Market.History[^2].Prices[selectedCoin];
            var percent = ServerRoomDisplay.DifferencePercent(price, previous);
            dailyChange.text = Web("change", percent > 0 ? "+" : "", Number(percent));
            SetBrowserTone(dailyChange, percent > 0 ? BrowserTone.Gain : percent < 0 ? BrowserTone.Loss : WebMuted);
        }
        else { dailyChange.text = Web("no_change"); SetBrowserTone(dailyChange, WebMuted); }
        tradeTitle.text = Web("trade_title", CoinName(wallet.Id));
        walletValues[0].text = Web("coin_units", Quantity(wallet.MicroUnits));
        walletValues[1].text = Web("cash_unit", PriceNumber(wallet.Cost));
        walletValues[2].text = Web("cash_unit", average);
        walletValues[3].text = Web("cash_unit", PriceNumber(price * (wallet.MicroUnits / 1000000m)));
        long maximum = 0;
        if (TradingReady(current) && !owner.ServerRoom.TryMaximumTrade(wallet.Id, false, out maximum)) { SuspendRead(); return; }
        if (maximum > 0)
        {
            if (!owner.ServerRoom.TryTradeQuote(wallet.Id, maximum, false, out var sale)) { SuspendRead(); return; }
            walletValues[4].text = Web("maximum_sell_metric", sale.CashDelta, Quantity(maximum));
        }
        else walletValues[4].text = H("no_sellable");
        walletValues[5].text = PriceNumber(wallet.ResidueCoin);
        RefreshBrowserTradeAmount(browserTradeBuy ? null : maximum);
    }

    private void RefreshBrowserTradeAmount(long? displayedMaximum = null)
    {
        if (!UiElements.Alive(tradeAmount) || !UiElements.Alive(quantity)) return;
        tradeAmount.gameObject.SetActive(true);
        foreach (var label in tradeQuoteLabels.Concat(tradeQuoteValues)) label.gameObject.SetActive(false);
        var current = owner.ServerRoom.Current;
        var ready = current != null && current.Enabled && current.Market.Initialized && TradingReady(current);
        Bind(tradeBuy, M3("buy"), true, () => SelectBrowserTradeDirection(true));
        Bind(tradeSell, M3("sell"), true, () => SelectBrowserTradeDirection(false));
        StyleWidget(tradeBuy, browserTradeBuy ? WebSelected : WebPaper, browserTradeBuy ? WebBlue : WebMuted);
        StyleWidget(tradeSell, !browserTradeBuy ? WebSelected : WebPaper, !browserTradeBuy ? WebBlue : WebMuted);
        Bind(tradeConfirm, M3(browserTradeBuy ? "buy" : "sell"), ready, () => PreviewTrade(browserTradeBuy, false));
        StyleWidget(tradeConfirm, WebBlue, BrowserTone.OnAccent);
        var id = ServerRoomState.CoinIds[selectedCoin];
        var maximum = displayedMaximum.GetValueOrDefault();
        if (ready && !displayedMaximum.HasValue && !owner.ServerRoom.TryMaximumTrade(id, browserTradeBuy, out maximum)) { SuspendRead(); return; }
        var capacity = ready ? Quantity(maximum) : "—";
        tradeCash.text = browserTradeBuy ? Web("funds_buy", Cash(), capacity) : Web("funds_sell", Cash(), capacity);
        Bind(tradeAll, M3("sell_all", Quantity(maximum)), ready && !browserTradeBuy && maximum > 0, () =>
        {
            // The maximum can include 1e-6 units. Retain the exact input channel rather
            // than re-parsing the four-decimal manual-entry text or selling the whole wallet.
            if (!owner.ServerRoom.TryMaximumTrade(ServerRoomState.CoinIds[selectedCoin], false, out var latest)) { SuspendRead(); return; }
            if (latest <= 0) { Present(null, new InvalidOperationException(H("no_trade_capacity"))); return; }
            FillTradeMaximum(latest); PreviewTrade(false, false);
        }, !browserTradeBuy);
        StyleWidget(tradeAll, WebPaper, WebBlue);
        if (!ready) { tradeAmount.text = M3("not_ready"); return; }
        if (!ReadTradeInput(out var units, out var inputError))
        {
            tradeAmount.text = H("invalid_quantity") + "\n" + inputError;
            appliedInteraction = null;
            tradeConfirm.Allowed = false;
            StyleWidget(tradeConfirm, WebBlue, BrowserTone.OnAccent);
            tradingHint.text = H("trade_hint");
            return;
        }
        if (units > maximum)
        {
            tradeAmount.text = H(browserTradeBuy ? "buy_limit" : "sell_limit", Quantity(maximum));
            appliedInteraction = null;
            tradeConfirm.Allowed = false; StyleWidget(tradeConfirm, WebBlue, BrowserTone.OnAccent);
            tradingHint.text = H("trade_hint"); return;
        }
        if (!owner.ServerRoom.TryTradeQuote(id, units, browserTradeBuy, out var quote)) { SuspendRead(); return; }
        if (quote.CashDelta == 0)
        {
            tradeAmount.text = LanguageText.Get("serverroom.trade.minimum_proceeds");
            appliedInteraction = null;
            tradeConfirm.Allowed = false;
            StyleWidget(tradeConfirm, WebBlue, BrowserTone.OnAccent);
            tradingHint.text = H("trade_hint");
            return;
        }
        // Read the authoritative quote; this is presentation of its average depth impact,
        // not a second price/fee implementation. Effective collection benefits are in FeeRate.
        var slippage = ServerRoomDisplay.Slippage(quote.Value, quote.Quantity, quote.Price);
        tradeAmount.text = Web("direction_quote", PriceNumber(quote.Value), Number(quote.FeeRate * 100m), PriceNumber(quote.Fee),
            slippage > 0 ? "+" : "", Number(slippage), Web(browserTradeBuy ? "cash_payment" : "cash_receipt"), Math.Abs(quote.CashDelta));
        tradeQuoteLabels[0].text = Web("quote_value");
        tradeQuoteLabels[1].text = Web("quote_fee", Number(quote.FeeRate * 100m));
        tradeQuoteLabels[2].text = Web("quote_slippage");
        tradeQuoteLabels[3].text = Web(browserTradeBuy ? "cash_payment" : "cash_receipt");
        tradeQuoteValues[0].text = Web("cash_unit", PriceNumber(quote.Value));
        tradeQuoteValues[1].text = Web("cash_unit", PriceNumber(quote.Fee));
        tradeQuoteValues[2].text = (slippage > 0 ? "+" : "") + Number(slippage) + "%";
        tradeQuoteValues[3].text = Web("cash_unit", Math.Abs(quote.CashDelta));
        foreach (var label in tradeQuoteLabels.Concat(tradeQuoteValues)) label.gameObject.SetActive(true);
        tradeAmount.gameObject.SetActive(false);
        tradingHint.text = H("trade_hint");
    }

    private void SelectBrowserTradeDirection(bool buy)
    {
        browserTradeBuy = buy;
        RefreshBrowserTradeAmount(); SyncInteraction();
    }

    // Collection effects have their own revision. Invalidate the existing visible-view
    // refresh on the game-thread event; no new polling or frame callback is introduced.
    private void InvalidateBrowserBenefits() => renderedRevision = null;
    private void InvalidateBrowserOrders() => renderedRevision = null;

    private void RefreshBrowserChartDecor(ServerRoomState.Document current)
    {
        var market = current?.Market;
        var available = market?.Initialized == true && market.History.Count > 0;
        chartEndPoint.SetActive(available);
        if (!available)
        { chartRightHigh.text = chartRightLow.text = chartFirstDay.text = chartLastDay.text = ""; return; }
        var prices = market.History.Select(day => day.Prices[selectedCoin]).ToArray();
        var low = prices.Min(); var high = prices.Max(); var span = high - low;
        chartRightHigh.text = PriceNumber(high); chartRightLow.text = PriceNumber(low);
        chartFirstDay.text = Web("day", market.History[0].Day);
        chartLastDay.text = Web("day", market.History[^1].Day);
        var y = prices.Length == 1 || span == 0 ? 113 : 38 + (float)((high - prices[^1]) / span) * 150;
        UiElements.Place(chartEndPoint, 621, y - 3, 6, 6);
    }

    private void PlaceBrowserCoinMenu(ActionWidget anchor)
    {
        var position = coinMenu.transform.parent.InverseTransformPoint(anchor.Root.transform.position);
        var height = UiElements.Rect(anchor.Root).sizeDelta.y;
        var y = -position.y + height + 2;
        if (y + 180 > 588) y = Math.Max(124, -position.y - 182);
        UiElements.Place(coinMenu, Math.Clamp(position.x, 0, BrowserWidth - 178), y, 178, 180);
    }
    private void OpenBrowserCoinMenu(string record, int row)
    {
        ClearFocus(); CancelConfirmation(); coinMenuRecord = record; bulkMenuOpen = false;
        PlaceBrowserCoinMenu(minerCoin[row]);
        RefreshContent(); SyncInteraction();
    }

    private void OpenBrowserBulkMenu()
    {
        ClearFocus(); CancelConfirmation(); coinMenuRecord = ""; bulkMenuOpen = !bulkMenuOpen;
        PlaceBrowserCoinMenu(bulkCoin);
        RefreshContent(); SyncInteraction();
    }

    private void CloseBrowserMenus() { coinMenuRecord = ""; bulkMenuOpen = false; if (UiElements.Alive(coinMenu)) coinMenu.SetActive(false); }

    private void RefreshBrowserCoinMenu(ServerRoomState.Document current)
    {
        var mining = mode == PanelMode.Computer && selectedPage == 1 && current != null && current.Enabled;
        if (!mining || browserMinimized) CloseBrowserMenus();
        var miners = mining ? current.Racks.Count(r => r.Kind == "mining") : 0;
        if (mining)
        {
            Bind(bulkCoin, CoinName(ServerRoomState.CoinIds[bulkCoinIndex]), miners > 0, OpenBrowserBulkMenu);
            Bind(bulkApply, Web("bulk_apply"), miners > 0, () => Execute(() => owner.ServerRoom.MineAll(ServerRoomState.CoinIds[bulkCoinIndex])));
            StyleWidget(bulkCoin); StyleWidget(bulkApply, WebBrown, BrowserTone.OnAccent);
        }
        if (coinMenuRecord != "" && !current.Racks.Where(r => r.Kind == "mining")
            .OrderBy(r => r.Priority).ThenBy(r => r.RackIndex).Skip(minerPage * 5).Take(5)
            .Any(r => r.RecordId == coinMenuRecord)) CloseBrowserMenus();
        var open = mining && (bulkMenuOpen || coinMenuRecord != "");
        coinMenu.SetActive(open);
        if (!open) return;
        coinMenu.transform.SetAsLastSibling();
        for (var i = 0; i < 5; i++)
        {
            var coin = i; var record = coinMenuRecord;
            Bind(coinOptions[i], CoinName(ServerRoomState.CoinIds[i]), true, () =>
            {
                if (record == "") { bulkCoinIndex = coin; CloseBrowserMenus(); RefreshContent(); SyncInteraction(); }
                else { CloseBrowserMenus(); Execute(() => owner.ServerRoom.MineCoin(record, ServerRoomState.CoinIds[coin])); }
            });
            StyleWidget(coinOptions[i], bulkMenuOpen && i == bulkCoinIndex ? WebSelected : WebPaper);
        }
    }

    private TextMeshProUGUI catalogEmpty;
    private void RefreshBrowserCatalog(ServerRoomState.Document current)
    {
        var view = owner.ServerOrders.Open(selectedOrderId);
        var selectedOrder = view.Display.Orders.FirstOrDefault(o => o.Id == selectedOrderId);
        if (selectedOrderId != "" && (selectedOrder == null || !selectedOrder.Editable))
        {
            selectedOrderId = "";
            view = owner.ServerOrders.Open();
        }
        var catalog = view.Display;
        var token = view.Token;
        var ready = catalog.Ready;
        var orders = catalog.Orders;
        if (!catalog.DirectedUnlocked && catalogKind == "directed") catalogKind = "components";
        catalogOrdersHeading.text = Web("orders");
        catalogSummary.text = !ready ? M2("order_unavailable") : catalog.Enabled ?
            Web("shared_summary", orders.Count, catalog.Limit, catalog.HighestTier) :
            Web("shared_unavailable", orders.Count, catalog.Limit);
        for (var category = 0; category < catalogCategories.Count; category++)
        {
            var parameter = category; var kind = category == 0 ? "machines" : category == 1 ? "components" : category == 2 ? "equipment" : "directed";
            if (kind == "directed" && !catalog.DirectedUnlocked) continue;
            Bind(catalogCategories[category], kind == "directed" ? LanguageText.Get("serverroom.web.directed") : Web(kind),
                true, () => NavigateBrowser(new ServerRoomBrowserNavigation.Route(ServerRoomBrowserNavigation.Page.Catalog, parameter)));
            StyleWidget(catalogCategories[category], kind == catalogKind ? BrowserTone.CatalogSelected : WebPaper, WebBrown);
        }
        var highest = catalog.HighestTier;
        var directed = catalogKind == "directed";
        var components = directed || catalogKind == "components";
        var models = catalog.Catalog.Where(row => (row.Tier == 5) == directed).ToArray();
        var equipment = catalogKind == "equipment";
        // Read only when the catalog is opened/refreshed or its existing revision changes.
        // Never scan native inventories from a frame callback.
        var storedCounts = components ? WorkroomOwnedCounts.Read(owner) : null;
        var count = equipment ? ServerOrderCatalog.EquipmentKinds.Count : components ? models.Length : 10;
        catalogEmpty.gameObject.SetActive(components && count == 0);
        catalogEmpty.text = !ready ? M2("order_unavailable") : !catalog.ComponentUnlocked ? Web("component_locked") : LanguageText.Get("serverroom.catalog.empty");
        for (var i = 0; i < 10; i++)
        {
            productCards[i].SetActive(i < count);
            if (i >= count) continue;
            var replacement = selectedOrderId;
            // Cards are laid out row-first: each tier has mining on the left and a server on the right.
            var kind = equipment ? ServerOrderCatalog.EquipmentKinds[i] : components ? models[i].Kind : i % 2 == 0 ? ServerRoomMachine.Mining : ServerRoomMachine.Server;
            var tier = equipment ? 1 : components ? models[i].Tier : i / 2 + 1;
            productStoredCounts[i].gameObject.SetActive(components);
            if (components)
            {
                var identifier = ServerOrderCatalog.Identifier(kind, tier);
                productStoredCounts[i].text = storedCounts == null ? Web("stored_unknown") :
                    Web("stored_count", storedCounts.GetValueOrDefault(identifier));
            }
            var unlocked = equipment || (components ? models[i].Unlocked : tier <= highest);
            var available = !components || models[i].Available;
            long baseValue;
            if (equipment)
            {
                productImages[i].sprite = ItemSprites.Get(ServerOrderCatalog.Identifier(kind, tier));
                productNames[i].text = EquipmentName(kind);
                productSlots[i].text = Web("equipment_stock");
                baseValue = ServerOrderCatalog.EquipmentPrice(kind);
            }
            else if (components)
            {
                var item = ComponentCatalog.Find(ServerOrderCatalog.Identifier(kind, tier)) ?? throw new InvalidOperationException("配件目录型号未注册。");
                productImages[i].sprite = ItemSprites.Get(item.SpriteKey); productNames[i].text = ComponentItemText.Name(item);
                productSlots[i].text = Web(available ? "component_stock" : "component_taken"); baseValue = MarketQuoteRuntime.StandardOrderProcurementQuote(item,
                    NativeGameAccess.ExistingStore.contrabandMarkupHigh, catalog.ComponentUnlocked);
            }
            else
            {
                var definition = ServerRoomMachine.DefinitionFor(kind, tier);
                productImages[i].sprite = UiSurfaceAssets.Artwork(ServerRoomHardware.ArtworkName(definition));
                productNames[i].text = MachineName(definition);
                productSlots[i].text = definition.Kind == ServerRoomMachine.Mining ? Web("catalog_slots_gpu", definition.GpuSlots) : Web("catalog_slots_server", definition.CpuSlots, definition.RamSlots);
                baseValue = definition.BaseValue;
            }
            // Missing artwork keeps the empty grounded frame; it must not show Unity's white quad.
            UiElements.Place(productImages[i].gameObject, 8, 15, 64, 38);
            if (components)
            {
                var rect = productImages[i].rectTransform;
                rect.pivot = new Vector2(.5f, .5f);
                rect.anchoredPosition = new Vector2(40, -34);
            }
            else if (equipment)
            {
                // PreserveAspect uses the RectTransform pivot for letterboxing.
                // Center the alpha bounds inside the existing 64x38 artwork frame:
                // machine 128x96: (2,1)..(124,94); module 64x64: (1,3)..(62,59).
                var rect = productImages[i].rectTransform;
                rect.pivot = new Vector2(.5f, .5f);
                rect.anchoredPosition = kind == "batch_service_tool"
                    ? new Vector2(40 + 19f / 96, -34)
                    : kind == "deep_disassembly_module" ? new Vector2(40, -34 - 19f / 64) : new Vector2(40, -34);
            }
            productImages[i].enabled = UiElements.Alive(productImages[i].sprite);
            productImages[i].color = Color.white;
            productPrices[i].text = !components && catalog.ComponentUnlocked ? Web("discount_price", PriceNumber(baseValue * .9m)) : Web("base_price", baseValue);
            Bind(catalogProducts[i], !unlocked ? Web("product_locked") : !available ? Web("component_taken") : Web(replacement == "" ? "add_order" : "replace_order"),
                catalog.CanChoose(unlocked, available, replacement != ""),
                () => Execute(() =>
                {
                    var applied = replacement == "" ? owner.ServerOrders.Add(token, kind, tier) :
                        owner.ServerOrders.Replace(token, replacement, kind, tier);
                    if (!applied) throw new InvalidOperationException(M2("order_unavailable"));
                    selectedOrderId = "";
                }));
            StyleWidget(catalogProducts[i], WebBrown, BrowserTone.OnAccent);
        }
        for (var i = 0; i < 5; i++)
        {
            var occupied = i < orders.Count;
            var unlocked = ready && i < catalog.Limit;
            emptyOrders[i].text = unlocked ? Web("empty_order", i + 1) : Web("reservation_slot_locked", i + 1);
            emptyOrders[i].gameObject.SetActive(!occupied);
            reservationNames[i].gameObject.SetActive(occupied);
            reservationDetails[i].gameObject.SetActive(occupied);
            reservationSolidBorders[i].SetActive(occupied);
            reservationEmptyBorders[i].SetActive(!occupied && unlocked);
            SetBrowserTone(reservationFaces[i], occupied ? WebSelected : unlocked ? WebPaper : BrowserTone.Subtle);
            orderActions[i].Root.SetActive(occupied); cancelActions[i].Root.SetActive(occupied);
            if (!occupied)
            {
                Bind(orderActions[i], "", false, null, false);
                Bind(cancelActions[i], "", false, null, false);
                continue;
            }
            var order = orders[i]; var editable = order.Editable; var selected = selectedOrderId == order.Id;
            var name = OrderProductName(order.Kind, order.Tier);
            reservationNames[i].text = Web("reservation_name", i + 1, name);
            Bind(orderActions[i], Web(selected ? "reservation_edit_selected" : "reservation_edit"), editable,
                () => { selectedOrderId = selected ? "" : order.Id; RefreshContent(); SyncInteraction(); });
            StyleWidget(orderActions[i], selected ? BrowserTone.CatalogSelected : WebSelected, WebBrown);
            reservationDetails[i].text = ServerOrderCatalog.WithdrawnVariant(order.Kind) != null ?
                LanguageText.Get("workroom.component.unavailable") : Web(order.Placed ? "reservation_arrived" : "reservation_due", order.DueDay);
            Bind(cancelActions[i], M2("order_cancel_short"), editable, () => Execute(() =>
            {
                if (!owner.ServerOrders.Cancel(token, order.Id)) throw new InvalidOperationException(M2("order_unavailable"));
                if (selectedOrderId == order.Id) selectedOrderId = "";
            }));
            StyleWidget(cancelActions[i], WebSelected, WebBrown);
        }
        catalogNote.text =
            (selectedOrderId == "" ? "" : Web("reservation_hint", Array.FindIndex(orders.ToArray(), o => o.Id == selectedOrderId) + 1) + " ") +
            (directed ? LanguageText.Get("serverroom.directed.terms") + " " : components && catalog.CatalogDay >= 0 ? Web("component_day", catalog.CatalogDay) + " " : "") +
            (equipment ? Web("equipment_terms") + " " : "") + Web("catalog_terms");
    }

    internal static string OrderProductName(string kind, int tier) =>
        ServerOrderCatalog.WithdrawnVariant(kind) is { } held ?
            kind.Substring(held.Owner.Tag == ComponentCatalog.CpuTag ? ComponentCatalog.AmdCpuPrefix.Length :
                ComponentCatalog.AmdBoardPrefix.Length).Replace('_', ' ').ToUpperInvariant() :
        ServerOrderCatalog.IsEquipment(kind) ? EquipmentName(kind) :
        ServerOrderCatalog.IsComponent(kind) ? ComponentItemText.Name(ComponentCatalog.Find(ServerOrderCatalog.Identifier(kind, tier))!) :
        MachineName(ServerRoomMachine.DefinitionFor(kind, tier));

    private static string EquipmentName(string kind) => kind switch
    {
        "batch_service_tool" => LanguageText.Get("production.batch_service_tool.name"),
        "deep_disassembly_module" => LanguageText.Get("production.deep_disassembly_module.name"),
        "component_scanner" => LanguageText.Get("production.component_scanner.name"),
        "case_former" => LanguageText.Get("production.case_former.name"),
        "parts_mill" => LanguageText.Get("production.parts_mill.name"),
        "chip_packager" => LanguageText.Get("production.chip_packager.name"),
        _ => throw new InvalidOperationException("设备型号无效。")
    };

    private void ReleaseBrowserReferences()
    {
        owner.CollectionEffects.BenefitsChanged -= InvalidateBrowserBenefits;
        owner.ServerOrders.Changed -= InvalidateBrowserOrders;
        productionCards.Clear(); productionQuantities.Clear(); materialBasketQuantities.Clear(); dieBasketQuantities.Clear(); earlyCpuQuantities.Clear();
        productionBrowser = null;
        productionTerms = productionStatus = productionFeedback = productionPageCount = null;
        productionPrevious = productionNext = productionSubmitOrder = pendingPrevious = pendingNext = null;
        productionPrintPage = productionSite = pendingPage = 0;
        ReleaseBrowserThemeReferences();
        ReleaseHardcoreReferences();
        ReleaseCoinArtworkReferences();
        browserFrame = browserDesktop = browserRack = browserCatalog = browserSidebar = coinMenu = null;
        browserAddress = browserDay = taskbarDay = overviewNote = overviewRightTitle = tradeTitle = tradeAmount = tradeCash = catalogSummary = catalogNote = catalogOrdersHeading = dailyChange = null;
        browserBack = browserForward = browserRefresh = browserHome = browserMinimize = taskbarExit = bulkCoin = bulkApply = null;
        browserSites.Clear(); desktopSites.Clear(); taskbarSites.Clear(); managementLinks.Clear(); catalogCategories.Clear(); catalogProducts.Clear(); coinOptions.Clear(); browserIcons.Clear();
        orderActions.Clear(); cancelActions.Clear(); productCards.Clear();
        overviewValues.Clear(); overviewNames.Clear(); overviewDetails.Clear(); overviewStates.Clear(); overviewMarkers.Clear(); overviewHoles.Clear();
        productImages.Clear(); productNames.Clear(); productSlots.Clear(); productPrices.Clear(); emptyOrders.Clear(); walletValues.Clear();
        productStoredCounts.Clear();
        overviewPills.Clear(); reservationFaces.Clear(); reservationSolidBorders.Clear(); reservationEmptyBorders.Clear();
        reservationNames.Clear(); reservationDetails.Clear(); coinListPrices.Clear(); coinListChanges.Clear();
        tradeQuoteLabels.Clear(); tradeQuoteValues.Clear();
        managementHint = chartCoinTitle = chartRightHigh = chartRightLow = chartFirstDay = chartLastDay = null;
        chartEndPoint = null; tradeConfirm = null; browserTradeBuy = true;
        minerStates.Clear(); switchKnobs.Clear(); compactGroups.Clear();
        powerCapacity = coolingCapacity = powerNext = coolingNext = rackState = confirmPager = null;
        powerLoad = coolingLoad = null; confirmPrevious = confirmNext = null; confirmPage = 0;
        browserNavigation.Reset(); browserMinimized = bulkMenuOpen = false; coinMenuRecord = ""; catalogKind = "machines"; bulkCoinIndex = 0;
    }
}
