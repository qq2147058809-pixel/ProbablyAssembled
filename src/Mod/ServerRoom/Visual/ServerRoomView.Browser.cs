#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

using BrowserTone = PCExpansion.ServerRoomBrowserPalette.Tone;

namespace PCExpansion;

internal sealed partial class ServerRoomView
{
    private const float BrowserWidth = 1120, BrowserHeight = 640;
    private const BrowserTone WebInk = BrowserTone.Ink;
    private const BrowserTone WebMuted = BrowserTone.Muted;
    private const BrowserTone WebLine = BrowserTone.Line;
    private const BrowserTone WebPaper = BrowserTone.Paper;
    private const BrowserTone WebBack = BrowserTone.Back;
    private const BrowserTone WebBlue = BrowserTone.Blue;
    private const BrowserTone WebSelected = BrowserTone.Selected;
    private const BrowserTone WebBrown = BrowserTone.Brown;
    private readonly ServerRoomBrowserNavigation browserNavigation = new();
    private readonly List<ActionWidget> browserSites = new(), desktopSites = new(), taskbarSites = new(), managementLinks = new();
    private readonly List<ActionWidget> catalogCategories = new(), catalogProducts = new(), coinOptions = new();
    private readonly List<ActionWidget> orderActions = new(), cancelActions = new();
    private readonly List<GameObject> productCards = new();
    private readonly List<TextMeshProUGUI> productStoredCounts = new();
    private readonly List<TextMeshProUGUI> overviewValues = new(), overviewNames = new(), overviewDetails = new(), overviewStates = new();
    private readonly List<Image> overviewMarkers = new(), productImages = new();
    private readonly List<GameObject> overviewHoles = new();
    private readonly Dictionary<ActionWidget, Image> browserIcons = new();
    private readonly List<TextMeshProUGUI> walletValues = new(), productNames = new(), productSlots = new(), productPrices = new(), emptyOrders = new();
    private readonly List<Image> overviewPills = new(), reservationFaces = new();
    private readonly List<GameObject> reservationSolidBorders = new(), reservationEmptyBorders = new();
    private readonly List<TextMeshProUGUI> reservationNames = new(), reservationDetails = new(), coinListPrices = new(), coinListChanges = new();
    private readonly List<TextMeshProUGUI> tradeQuoteLabels = new(), tradeQuoteValues = new();
    private TextMeshProUGUI managementHint, chartCoinTitle, chartRightHigh, chartRightLow, chartFirstDay, chartLastDay;
    private GameObject chartEndPoint;
    private ActionWidget tradeConfirm;
    private bool browserTradeBuy = true;
    private GameObject browserFrame, browserDesktop, browserRack, browserCatalog, browserSidebar, coinMenu;
    private TextMeshProUGUI browserAddress, browserDay, taskbarDay, overviewNote, overviewRightTitle, tradeTitle, tradeAmount, tradeCash, catalogSummary, catalogNote, catalogOrdersHeading, dailyChange;
    private ActionWidget browserBack, browserForward, browserRefresh, browserHome, browserMinimize;
    private ActionWidget taskbarExit, bulkCoin, bulkApply;
    private string catalogKind = "machines", coinMenuRecord = "";
    private bool browserMinimized, bulkMenuOpen;
    private int bulkCoinIndex;
    private readonly List<TextMeshProUGUI> minerStates = new();
    private readonly Dictionary<ActionWidget, Image> switchKnobs = new();
    private readonly Dictionary<ActionWidget, CanvasGroup> compactGroups = new();
    private TextMeshProUGUI powerCapacity, coolingCapacity, powerNext, coolingNext, rackState, confirmPager;
    private Image powerLoad, coolingLoad;
    private ActionWidget confirmPrevious, confirmNext;
    private int confirmPage;

    private void CompactWidget(ActionWidget widget, float size = 12.5f, bool pill = false)
    {
        widget.Label.fontSize = size;
        widget.Label.richText = false;
        if (!compactGroups.TryGetValue(widget, out var group))
        {
            group = widget.Root.GetComponent<CanvasGroup>() ?? widget.Root.AddComponent<CanvasGroup>();
            compactGroups.Add(widget, group);
        }
        group.alpha = widget.Allowed ? 1 : .4f;
        var rect = UiElements.Rect(widget.Root);
        UiSurfaceAssets.Fill(widget.Root.GetComponent<Image>(),pill ? Math.Clamp((int)(rect.sizeDelta.y / 2), 1, 16) : 6);
    }
    private void MakeSwitch(ActionWidget widget)
    {
        widget.Label.gameObject.SetActive(false);
        switchKnobs.Add(widget, WebBox(widget.Root.transform, "Thumb", 3, 3, 14, 14, BrowserTone.OnAccent, true, radius: 7).GetComponent<Image>());
        widget.Root.AddComponent<CanvasGroup>();
    }
    private void StyleSwitch(ActionWidget widget, bool on)
    {
        SetBrowserTone(widget.Root.GetComponent<Image>(), on ? WebBlue : WebLine);
        UiSurfaceAssets.Fill(widget.Root.GetComponent<Image>(),10);
        UiElements.Place(switchKnobs[widget].gameObject, on ? 19 : 3, 3, 14, 14);
        widget.Root.GetComponent<CanvasGroup>().alpha = widget.Allowed ? 1 : .4f;
    }
    private TextMeshProUGUI StatePill(Transform parent, string name, float x, float y, float width)
    {
        var face = WebBox(parent, name, x, y, width, 20, BrowserTone.Subtle, true, radius: 10);
        return BrowserText(face.transform, "Text", "", 8, 0, width - 16, 20, 10.5f);
    }

    private static readonly string[] WebFontKeys = {
        "management", "market", "catalog", "workstation", "day", "quote_day", "ready", "refreshed", "home", "minimize", "exit",
        "overview", "mining", "operation", "cash", "night_fee", "running_leased", "wallet", "overview_note", "cabinet_left", "cabinet_right",
        "slot", "device", "state", "device_column", "power_column", "coin_column", "priority_column", "configure_column",
        "bulk_coin", "bulk_apply", "quote", "change", "no_change", "trade_title", "trade_quantity", "estimate", "available_cash",
        "holdings", "cost", "average", "valuation", "profit", "progress", "history", "history_unit", "orders",
        "catalog_summary", "catalog_slots_gpu", "catalog_slots_server", "base_price", "add_order", "replace_order", "product_locked",
        "empty_order", "catalog_note", "activation", "configured", "locked", "empty", "row_detail", "row_lease", "cash_unit", "coin_units",
        "machines", "components", "component_locked", "component_stock", "component_taken", "component_day", "discount_price", "catalog_terms", "shared_summary",
        "reservation_selected", "reservation_change", "reservation_locked", "reservation_hint", "reservation_edit", "reservation_edit_selected", "reservation_name",
        "theme", "theme_light", "theme_soft", "theme_dark", "overview_quick_start", "stored_count", "stored_unknown",
        "chart_buy", "chart_sell", "chart_buy_short", "chart_sell_short", "chart_daily_trade"
    };

    private static string Web(string key, params object[] arguments) => LanguageText.Get("serverroom.web." + key, arguments);

    // Only the redesigned pages opt into exact TMP sizes. Legacy pages keep WebLabel's metrics.
    private TextMeshProUGUI BrowserText(Transform parent, string name, string text, float x, float y, float w, float h,
        float size = 12, BrowserTone? color = null, bool strong = false, bool wrap = false, bool right = false)
    {
        var label = WebLabel(parent, name, text, x, y, w, h, size, true, wrap, color);
        label.fontSize = size;
        label.fontStyle = strong ? FontStyles.Bold : FontStyles.Normal;
        label.alignment = right ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft;
        return label;
    }

    private GameObject BrowserCard(Transform parent, string name, float x, float y, float w, float h,
        BrowserTone face = WebPaper, BrowserTone edge = WebLine, int radius = 10)
    {
        var card = BrowserBox(parent, name, x, y, w, h, face);
        UiSurfaceAssets.Fill(card.GetComponent<Image>(),radius);
        var border = BrowserBox(card.transform, "Border", 0, 0, w, h, edge).GetComponent<Image>();
        UiSurfaceAssets.Outline(border,radius);
        return card;
    }

    private void BrowserDashedBorder(Transform parent, float width, float height)
    {
        for (var x = 4f; x < width - 4; x += 10)
        {
            BrowserBox(parent, "DashTop", x, 0, Math.Min(5, width - 4 - x), 1, WebLine);
            BrowserBox(parent, "DashBottom", x, height - 1, Math.Min(5, width - 4 - x), 1, WebLine);
        }
        for (var y = 4f; y < height - 4; y += 10)
        {
            BrowserBox(parent, "DashLeft", 0, y, 1, Math.Min(5, height - 4 - y), WebLine);
            BrowserBox(parent, "DashRight", width - 1, y, 1, Math.Min(5, height - 4 - y), WebLine);
        }
    }

    private TextMeshProUGUI WebLabel(Transform parent, string name, string text, float x, float y, float w, float h,
        float size = 15, bool left = true, bool wrap = false, BrowserTone? color = null)
    {
        var label = Label(parent, name, text, x, y, w, h, size, left, wrap);
        label.fontStyle = FontStyles.Normal;
        SetBrowserTone(label, color ?? WebInk);
        label.overflowMode = TextOverflowModes.Ellipsis;
        return label;
    }

    private GameObject WebBox(Transform parent, string name, float x, float y, float w, float h, BrowserTone color,
        bool round = false, bool raycast = false, int radius = RenderingGeometry.ControlRadius,
        RenderingGeometry.Corners corners = RenderingGeometry.Corners.All)
    {
        var go = BrowserBox(parent, name, x, y, w, h, color, raycast);
        if (round)
        {
            if (corners == RenderingGeometry.Corners.All) UiSurfaceAssets.Fill(go.GetComponent<Image>(),radius);
            else UiSurfaceAssets.Fill(go.GetComponent<Image>(), radius, corners);
        }
        return go;
    }

    private void WebBorder(Transform parent, string name, float x, float y, float w, float h, BrowserTone? color = null,
        int radius = RenderingGeometry.ControlRadius)
    {
        var c = color ?? WebLine;
        if (radius > 0)
        {
            var outline = BrowserBox(parent, name, x, y, w, h, c).GetComponent<Image>();
            UiSurfaceAssets.Outline(outline, radius);
            return;
        }
        BrowserBox(parent, name + "Top", x, y, w, 1, c); BrowserBox(parent, name + "Bottom", x, y + h - 1, w, 1, c);
        BrowserBox(parent, name + "Left", x, y, 1, h, c); BrowserBox(parent, name + "Right", x + w - 1, y, 1, h, c);
    }

    private GameObject CreateBrowserButton(Transform parent, string name, Color color, Action action)
    {
        var image = UiElements.Image(parent, name, color, true);
        UiSurfaceAssets.Fill(image);
        var button = image.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.transition = Selectable.Transition.ColorTint;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        SetBrowserTone(image, WebPaper);
        RegisterBrowserSelectable(button);
        button.onClick.AddListener(new UnityAction(action));
        return image.gameObject;
    }

    private void StyleWidget(ActionWidget widget, BrowserTone? background = null, BrowserTone? ink = null, bool border = false)
    {
        widget.Background = background; widget.Ink = ink;
        if (compactGroups.TryGetValue(widget, out var group)) group.alpha = widget.Allowed ? 1 : .4f;
        SetBrowserTone(widget.Root.GetComponent<Image>(), widget.Allowed ? background ?? WebPaper : WebBack);
        SetBrowserTone(widget.Label, widget.Allowed ? ink ?? WebInk : WebMuted);
        if (browserIcons.TryGetValue(widget, out var icon)) SetBrowserTone(icon, widget.Allowed ? ink ?? WebInk : WebMuted);
        if (border)
        {
            var rect = UiElements.Rect(widget.Root);
            WebBorder(widget.Root.transform, "Border", 0, 0, rect.sizeDelta.x, rect.sizeDelta.y);
        }
    }

    private Image BrowserIcon(Transform parent, string name, ServerRoomBrowserArt.Icon icon, float x, float y, float size, BrowserTone color)
    {
        var image = BrowserBox(parent, name, x, y, size, size, color).GetComponent<Image>();
        image.sprite = ServerRoomBrowserArt.GetIcon(icon);
        image.type = Image.Type.Simple; image.raycastTarget = false;
        return image;
    }

    private void AddBrowserWidgetIcon(ActionWidget widget, ServerRoomBrowserArt.Icon icon, bool onlyIcon = true)
    {
        var rect = UiElements.Rect(widget.Root);
        var x = onlyIcon ? (rect.sizeDelta.x - 16) / 2 : rect.sizeDelta.x - 23;
        browserIcons.Add(widget, BrowserIcon(widget.Root.transform, "Icon", icon, x, (rect.sizeDelta.y - 16) / 2, 16, WebInk));
        if (onlyIcon) widget.Label.gameObject.SetActive(false);
        else UiElements.Place(widget.Label.gameObject, 4, 0, rect.sizeDelta.x - 29, rect.sizeDelta.y);
    }

    private void WebGlyph(Transform parent, string name, float x, float y, int site, BrowserTone color)
    {
        if (site == 0)
        {
            WebBorder(parent, name, x, y, 16, 16, color, 0);
            BrowserBox(parent, name + "Row", x + 2, y + 7, 12, 1, color);
            BrowserBox(parent, name + "DotA", x + 3, y + 3, 2, 2, color);
            BrowserBox(parent, name + "DotB", x + 3, y + 11, 2, 2, color);
        }
        else if (site == 1)
        {
            BrowserBox(parent, name + "X", x, y + 15, 17, 1, color); BrowserBox(parent, name + "Y", x, y, 1, 16, color);
            var line = BrowserBox(parent, name + "Trend", x + 3, y + 12, 15, 2, color);
            UiElements.Rect(line).localEulerAngles = new Vector3(0, 0, 33);
        }
        else if (site == 3)
        {
            WebBorder(parent, name, x, y + 3, 16, 12, color, 0);
            BrowserBox(parent, name + "Lid", x, y + 7, 16, 1, color);
            BrowserBox(parent, name + "Latch", x + 7, y + 7, 3, 3, color);
        }
        else if (site == 5)
        {
            WebBorder(parent, name, x + 2, y, 13, 16, color, 0);
            BrowserBox(parent, name + "Title", x + 5, y + 4, 7, 1, color);
            BrowserBox(parent, name + "Text", x + 5, y + 9, 5, 1, color);
        }
        else if (site == 4)
        {
            WebBorder(parent, name, x + 3, y + 3, 10, 10, color, 0);
            for (var pin = 4; pin < 13; pin += 4)
            {
                BrowserBox(parent, name + "Top" + pin, x + pin, y, 1, 3, color);
                BrowserBox(parent, name + "Bottom" + pin, x + pin, y + 13, 1, 3, color);
            }
        }
        else
        {
            WebBorder(parent, name, x + 1, y + 2, 14, 13, color, 0);
            BrowserBox(parent, name + "Mid", x + 8, y + 3, 1, 11, color);
            BrowserBox(parent, name + "Top", x + 2, y + 5, 12, 1, color);
        }
    }

    private void DrawBrowserPanel()
    {
        panelFace = WebBox(panelSpace.transform, "BrowserWorkstation", 80, 40, BrowserWidth, BrowserHeight, WebPaper, true, true,
            RenderingGeometry.WindowRadius);
        panelFace.AddComponent<RectMask2D>();
        var frame = panelFace.transform;
        browserDesktop = WebBox(frame, "Desktop", 0, 0, BrowserWidth, 606, BrowserTone.Desktop, true, true,
            RenderingGeometry.WindowRadius, RenderingGeometry.Corners.Top);
        var slash = WebBox(browserDesktop.transform, "WallpaperGeometry", 470, 190, 670, 380, BrowserTone.Wallpaper);
        UiElements.Rect(slash).localEulerAngles = new Vector3(0, 0, 18);
        WebLabel(browserDesktop.transform, "Station", "PC expansion", 720, 278, 330, 44, 30, true, false, BrowserTone.DesktopInk);
        WebLabel(browserDesktop.transform, "StationCaption", Web("workstation"), 722, 327, 320, 26, 16, true, false, BrowserTone.DesktopInk);
        for (var i = 0; i < ServerRoomBrowserNavigation.SiteCount; i++)
        {
            var shortcut = Widget(browserDesktop.transform, "Shortcut" + i, 18, 10 + i * 98, 150, 92);
            SetBrowserTone(shortcut.Label, BrowserTone.TaskInk); shortcut.Label.fontSize = 15;
            UiElements.Place(shortcut.Label.gameObject, 0, 48, 150, 38);
            WebGlyph(shortcut.Root.transform, "Icon", 65, 17, i, BrowserTone.ShortcutInk);
            desktopSites.Add(shortcut);
        }
        browserFrame = WebBox(frame, "Browser", 0, 0, BrowserWidth, 606, WebPaper, true, true,
            RenderingGeometry.WindowRadius, RenderingGeometry.Corners.Top);
        var parent = browserFrame.transform;
        tabs = WebBox(parent, "BrowserTabs", 0, 0, BrowserWidth, 36, BrowserTone.Tabs, true, false,
            RenderingGeometry.WindowRadius, RenderingGeometry.Corners.Top);
        for (var i = 0; i < ServerRoomBrowserNavigation.SiteCount; i++)
        {
            var tab = Widget(tabs.transform, "Website" + i, 8 + i * 202, 4, 198, 32);
            UiSurfaceAssets.Fill(tab.Root.GetComponent<Image>(), RenderingGeometry.ControlRadius, RenderingGeometry.Corners.Top);
            tab.Label.fontSize = 14;
            UiElements.Place(tab.Label.gameObject, 34, 0, 158, 32);
            WebGlyph(tab.Root.transform, "Favicon", 10, 8, i, WebInk);
            browserSites.Add(tab);
        }
        browserMinimize = Widget(tabs.transform, "Minimize", 1074, 0, 46, 36);
        UiSurfaceAssets.Fill(browserMinimize.Root.GetComponent<Image>(), RenderingGeometry.WindowRadius, RenderingGeometry.Corners.TopRight);
        WebBox(parent, "Toolbar", 0, 36, BrowserWidth, 40, WebPaper);
        WebBorder(parent, "ToolbarBottom", 0, 75, BrowserWidth, 1);
        browserBack = Widget(parent, "Back", 8, 41, 32, 29);
        browserForward = Widget(parent, "Forward", 44, 41, 32, 29);
        browserRefresh = Widget(parent, "Refresh", 80, 41, 32, 29);
        AddBrowserWidgetIcon(browserBack, ServerRoomBrowserArt.Icon.Back);
        AddBrowserWidgetIcon(browserForward, ServerRoomBrowserArt.Icon.Forward);
        AddBrowserWidgetIcon(browserRefresh, ServerRoomBrowserArt.Icon.Refresh);
        WebBox(parent, "Address", 120, 41, 896, 29, BrowserTone.Address, true);
        BrowserIcon(parent, "AddressIcon", ServerRoomBrowserArt.Icon.Address, 136, 47, 16, WebMuted);
        browserAddress = WebLabel(parent, "AddressText", "", 166, 42, 831, 27, 13, true, false, WebMuted);
        browserHome = Widget(parent, "Home", 1072, 41, 36, 29);
        AddBrowserWidgetIcon(browserHome, ServerRoomBrowserArt.Icon.Home);
        WebBox(parent, "WebsiteHeader", 0, 76, BrowserWidth, 48, WebPaper);
        panelTitle = WebLabel(parent, "WebsiteName", "", 24, 83, 770, 33, 21);
        browserDay = WebLabel(parent, "GameDay", "", 890, 84, 206, 30, 13, false, false, WebMuted);
        BrowserBox(parent, "WebsiteDivider", 0, 123, BrowserWidth, 1, WebLine);
        DrawBrowserBusiness(parent);
        DrawBrowserRack(parent);
        DrawBrowserCatalog(parent);
        DrawProductionBrowser(parent);
        WebBox(parent, "StatusBar", 0, 588, BrowserWidth, 18, BrowserTone.Subtle);
        BrowserBox(parent, "StatusDivider", 0, 588, BrowserWidth, 1, WebLine);
        noticeLabel = WebLabel(parent, "BrowserStatus", "", 12, 589, 1096, 16, 12, true, false, WebMuted);
        WebBox(frame, "Taskbar", 0, 606, BrowserWidth, 34, BrowserTone.Taskbar, true, true,
            RenderingGeometry.WindowRadius, RenderingGeometry.Corners.Bottom);
        for (var i = 0; i < ServerRoomBrowserNavigation.SiteCount; i++)
        {
            var task = Widget(frame, "TaskWebsite" + i, 108 + i * 46, 607, 42, 32);
            task.Label.gameObject.SetActive(false);
            WebGlyph(task.Root.transform, "Icon", 13, 8, i, BrowserTone.TaskInk);
            taskbarSites.Add(task);
        }
        WebLabel(frame, "TaskStation", Web("workstation"), 398, 610, 520, 25, 12, true, false, BrowserTone.TaskMuted);
        taskbarExit = Widget(frame, "TaskExit", 6, 608, 98, 29);
        taskbarDay = WebLabel(frame, "TaskDay", "", 1008, 610, 100, 25, 12, false, false, BrowserTone.TaskInk);
        DrawBrowserConfirmation(frame);
        // Keep the fixed theme control above the confirmation shield, so appearance
        // can be changed while preserving the pending transaction and its terms.
        browserTheme = Widget(frame, "Theme", 1024, 41, 36, 29);
        AddBrowserWidgetIcon(browserTheme, ServerRoomBrowserArt.Icon.Theme);
        DrawBrowserThemeTooltip();
        ServerRoomBrowserTheme.Changed += ApplyBrowserTheme;
        RefreshBrowserThemeLabel();
        owner.CollectionEffects.BenefitsChanged += InvalidateBrowserBenefits;
        owner.ServerOrders.Changed += InvalidateBrowserOrders;
        browserDesktop.SetActive(false);
    }

    private GameObject BrowserPage(string name, bool management)
    {
        var root = WebBox(m3Content.transform, name, management ? 158 : 0, 0, management ? 962 : 1120, 464, WebBack);
        root.SetActive(false); return root;
    }

    private void DrawBrowserBusiness(Transform parent)
    {
        m3Content = UiElements.New("WebBusiness", parent);
        UiElements.Place(m3Content, 0, 124, 1120, 464);
        overviewPage = BrowserPage("Overview", true); miningPage = BrowserPage("Mining", true);
        tradingPage = BrowserPage("Exchange", false); operationPage = BrowserPage("Operation", true);
        browserSidebar = WebBox(m3Content.transform, "ManagementSidebar", 0, 0, 144, 464, BrowserTone.Sidebar);
        BrowserBox(browserSidebar.transform, "Divider", 143, 0, 1, 464, WebLine);
        for (var i = 0; i < 3; i++)
        {
            var link = Widget(browserSidebar.transform, "ManagementPage" + i, 9, 12 + i * 46, 126, 39);
            link.Label.fontSize = 15; managementLinks.Add(link);
        }
        managementHint = BrowserText(browserSidebar.transform, "Stage", H("sidebar_hint"), 12, 326, 120, 120, 10.5f, WebMuted, wrap: true);
        DrawBrowserOverview(); DrawBrowserMining(); DrawBrowserTrading(); DrawBrowserOperation();
        DrawHardcorePages();
        coinMenu = WebBox(parent, "CoinDropdown", 0, 0, 178, 180, WebPaper, true, true, RenderingGeometry.WindowRadius);
        WebBorder(coinMenu.transform, "DropdownBorder", 0, 0, 178, 180, radius: RenderingGeometry.WindowRadius);
        for (var i = 0; i < 5; i++)
        {
            var option = Widget(coinMenu.transform, "CoinOption" + i, 1, 1 + i * 35, 176, 35);
            if (i == 0 || i == 4)
                UiSurfaceAssets.Fill(option.Root.GetComponent<Image>(), RenderingGeometry.WindowRadius - 1,
                    i == 0 ? RenderingGeometry.Corners.Top : RenderingGeometry.Corners.Bottom);
            AddCoinWidgetArtwork(option, ServerRoomState.CoinIds[i], 16);
            coinOptions.Add(option);
        }
        coinMenu.SetActive(false); m3Content.SetActive(false);
    }

    private void DrawBrowserOverview()
    {
        var parent = overviewPage.transform;
        BrowserText(parent, "Title", Web("overview"), 16, 8, 930, 26, 20, WebBlue, strong: true);
        var banner = WebBox(parent, "QuickStartBanner", 16, 40, 930, 35, WebSelected, true);
        BrowserText(banner.transform, "QuickStart", Web("overview_quick_start"), 12, 0, 774, 35, 12, WebBlue);
        overviewMore = Widget(banner.transform, "OperatingForecast", 796, 5, 124, 25);
        overviewMore.Label.fontSize = 11.5f;
        var metricKeys = new[] { "cash", "night_fee", "running_stopped", "estimated_net" };
        for (var i = 0; i < 4; i++)
        {
            var card = BrowserCard(parent, "Metric" + i, 16 + i * 236, 85, 222, 65);
            BrowserIcon(card.transform, "MetricIcon", i == 0 ? ServerRoomBrowserArt.Icon.Address :
                i == 1 ? ServerRoomBrowserArt.Icon.Home : i == 2 ? ServerRoomBrowserArt.Icon.Refresh : ServerRoomBrowserArt.Icon.Forward,
                11, 11, 12, WebMuted);
            BrowserText(card.transform, "Title", i < 2 ? Web(metricKeys[i]) : H(metricKeys[i]), 29, 6, 182, 23, 11, WebMuted);
            overviewValues.Add(BrowserText(card.transform, "Value", "", 11, 31, 200, 25, 17, strong: true, right: true));
        }
        for (var cabinet = 0; cabinet < 2; cabinet++)
        {
            var x = 16 + cabinet * 472;
            BrowserCard(parent, "Cabinet" + cabinet, x, 160, 458, 252);
            var title = BrowserText(parent, "CabinetTitle" + cabinet, Web(cabinet == 0 ? "cabinet_left" : "cabinet_right"), x + 12, 165, 432, 26, 13, strong: true);
            if (cabinet == 1) overviewRightTitle = title;
            BrowserBox(parent, "CabinetHeadingLine" + cabinet, x + 12, 193, 434, 1, WebLine);
        }
        for (var i = 0; i < 10; i++)
        {
            var x = 16 + i / 5 * 472; var y = 195 + i % 5 * 43;
            var row = Widget(parent, "Rack" + i, x + 6, y, 446, 43);
            row.Label.gameObject.SetActive(false); overviewCards.Add(row);
            BrowserText(row.Root.transform, "Number", (i + 1).ToString("00"), 6, 0, 30, 43, 12, WebMuted, strong: true);
            overviewNames.Add(BrowserText(row.Root.transform, "Name", "", 40, 2, 238, 21, 12.5f, WebBlue));
            overviewDetails.Add(BrowserText(row.Root.transform, "Details", "", 40, 23, 238, 17, 10.5f, WebMuted));
            var pill = WebBox(row.Root.transform, "StatePill", 284, 11, 156, 20, BrowserTone.Subtle).GetComponent<Image>();
            UiSurfaceAssets.Fill(pill,10); overviewPills.Add(pill);
            var marker = BrowserBox(pill.transform, "StateShape", 7, 6, 8, 8, WebMuted).GetComponent<Image>();
            overviewMarkers.Add(marker);
            overviewHoles.Add(BrowserBox(marker.transform, "EmptyCenter", 1, 1, 4, 4, WebPaper));
            overviewStates.Add(BrowserText(pill.transform, "State", "", 21, 0, 129, 20, 10.5f, right: true));
            if (i % 5 != 4) BrowserBox(row.Root.transform, "Divider", 6, 42, 434, 1, WebLine);
        }
        overviewNote = BrowserText(parent, "Forecast", "", 16, 419, 930, 43, 11, WebMuted, wrap: true);
    }

    private void DrawBrowserMining()
    {
        var parent = miningPage.transform;
        BrowserText(parent, "Title", Web("mining"), 16, 8, 550, 30, 19, WebBlue, strong: true);
        bulkCoin = Widget(parent, "BulkCoin", 622, 8, 180, 32);
        AddBrowserWidgetIcon(bulkCoin, ServerRoomBrowserArt.Icon.ChevronDown, false);
        AddCoinWidgetArtwork(bulkCoin, ServerRoomState.CoinIds[0], 16, selector: true);
        bulkApply = Widget(parent, "BulkApply", 812, 8, 134, 32);
        CompactWidget(bulkCoin); CompactWidget(bulkApply);
        miningSummary = BrowserText(parent, "Fees", "", 16, 44, 930, 42, 12, WebMuted, wrap: true);
        BrowserCard(parent, "Miners", 16, 90, 930, 280);
        var headers = new[] { "device_column", "power_column", "coin_column", "priority_column", "state", "configure_column" };
        var xs = new float[] { 28, 324, 381, 544, 638, 852 };
        for (var i = 0; i < headers.Length; i++) BrowserText(parent, "Header" + i, Web(headers[i]), xs[i], 94, i == 0 ? 285 : 150, 24, 10.5f, WebMuted);
        for (var i = 0; i < 5; i++)
        {
            var y = 122 + i * 49;
            if (i > 0) BrowserBox(parent, "MinerDivider" + i, 28, y, 906, 1, WebLine);
            minerTexts.Add(BrowserText(parent, "Miner" + i, "", 28, y + 2, 285, 45, 12.5f, wrap: true));
            minerPower.Add(Widget(parent, "Power" + i, 325, y + 14, 36, 20)); MakeSwitch(minerPower[i]);
            minerCoin.Add(Widget(parent, "Coin" + i, 381, y + 9, 150, 30)); CompactWidget(minerCoin[i]);
            AddBrowserWidgetIcon(minerCoin[i], ServerRoomBrowserArt.Icon.ChevronDown, false);
            AddCoinWidgetArtwork(minerCoin[i], ServerRoomState.CoinIds[0], 16, selector: true);
            minerUp.Add(Widget(parent, "PriorityUp" + i, 544, y + 9, 32, 30));
            minerDown.Add(Widget(parent, "PriorityDown" + i, 580, y + 9, 32, 30));
            minerStates.Add(StatePill(parent, "State" + i, 628, y + 14, 207));
            minerConfigure.Add(Widget(parent, "Configure" + i, 848, y + 9, 86, 30));
            CompactWidget(minerUp[i]); CompactWidget(minerDown[i]); CompactWidget(minerConfigure[i]);
        }
        miningPrevious = Widget(parent, "Previous", 16, 382, 100, 28); miningNext = Widget(parent, "Next", 296, 382, 100, 28);
        miningPager = BrowserText(parent, "Page", "", 124, 382, 164, 28, 11, WebMuted);
        CompactWidget(miningPrevious); CompactWidget(miningNext);
        miningOutput = BrowserText(parent, "Output", "", 16, 419, 930, 42, 12, WebMuted, wrap: true);
    }

    private void DrawBrowserTrading()
    {
        var parent = tradingPage.transform;
        WebBox(parent, "CoinList", 0, 0, 158, 464, BrowserTone.Subtle);
        BrowserBox(parent, "CoinDivider", 157, 0, 1, 464, WebLine);
        for (var i = 0; i < 5; i++)
        {
            var tab = Widget(parent, "Coin" + i, 8, 12 + i * 75, 142, 67);
            tab.Label.fontSize = 12.5f; tab.Label.fontStyle = FontStyles.Normal;
            AddCoinWidgetArtwork(tab, ServerRoomState.CoinIds[i], 26);
            UiElements.Place(tab.Label.gameObject, 44, 4, 94, 22);
            coinListPrices.Add(BrowserText(tab.Root.transform, "Price", "", 44, 27, 94, 17, 10.5f));
            coinListChanges.Add(BrowserText(tab.Root.transform, "Change", "", 44, 45, 94, 17, 10.5f, WebMuted));
            coinTabs.Add(tab);
        }
        chart = WebBox(parent, "History", 174, 12, 678, 263, BrowserTone.Chart, true);
        UiSurfaceAssets.Fill(chart.GetComponent<Image>(),10);
        quoteCoinArtwork = CreateCoinArtwork(chart.transform, ServerRoomState.CoinIds[0], 12, 8, 20);
        chartCoinTitle = BrowserText(chart.transform, "HistoryTitle", "", 40, 4, 350, 28, 13, BrowserTone.ChartInk, strong: true);
        tradingSummary = BrowserText(chart.transform, "Quote", "", 396, 2, 268, 22, 17, BrowserTone.ChartInk, strong: true, right: true);
        dailyChange = BrowserText(chart.transform, "DailyChange", "", 396, 23, 268, 15, 10.5f, BrowserTone.ChartMuted, right: true);
        for (var i = 0; i < 3; i++) BrowserBox(chart.transform, "Grid" + i, 82, 38 + i * 75, 542, 1, BrowserTone.ChartGrid);
        for (var i = 0; i < 5; i++) BrowserBox(chart.transform, "VerticalGrid" + i, 82 + i * 135.5f, 38, 1, 150, BrowserTone.ChartGrid);
        chartHigh = BrowserText(chart.transform, "High", "", 4, 27, 71, 22, 10, BrowserTone.ChartMuted, right: true);
        chartLow = BrowserText(chart.transform, "Low", "", 4, 177, 71, 22, 10, BrowserTone.ChartMuted, right: true);
        chartRightHigh = BrowserText(chart.transform, "RightHigh", "", 628, 39, 46, 19, 10, BrowserTone.ChartMuted, right: true);
        chartRightLow = BrowserText(chart.transform, "RightLow", "", 628, 168, 46, 19, 10, BrowserTone.ChartMuted, right: true);
        chartFirstDay = BrowserText(chart.transform, "FirstDay", "", 82, 199, 230, 19, 10, BrowserTone.ChartMuted);
        chartLastDay = BrowserText(chart.transform, "LastDay", "", 394, 199, 230, 19, 10, BrowserTone.ChartMuted, right: true);
        BrowserText(chart.transform, "HistoryUnit", Web("history_unit"), 12, 236, 146, 18, 10.5f, BrowserTone.ChartMuted);
        chartDays = BrowserText(chart.transform, "HistoryDays", "", 166, 234, 498, 22, 10.5f, BrowserTone.ChartMuted, right: true);
        for (var i = 0; i < 29; i++) chartLines.Add(BrowserBox(chart.transform, "Segment" + i, 0, 0, 1, 2, BrowserTone.ChartLine));
        chartEndPoint = BrowserBox(chart.transform, "LastPricePoint", 0, 0, 6, 6, BrowserTone.ChartLine);
        DrawChartMarkers();
        UiSurfaceAssets.Fill(chartEndPoint.GetComponent<Image>(),3);
        chartEndPoint.SetActive(false);
        var fields = new[] { "holdings", "cost", "average", "valuation", "profit", "progress" };
        for (var i = 0; i < fields.Length; i++)
        {
            var card = BrowserCard(parent, "WalletMetric" + i, 174 + i % 3 * 230, 287 + i / 3 * 79, 218, 69, radius: 9);
            BrowserText(card.transform, "Title", i == 4 ? H("maximum_net") : i == 5 ? H("residue") : Web(fields[i]), 10, 6, 198, 18, 10.5f, WebMuted);
            walletValues.Add(BrowserText(card.transform, "Value", "", 10, 27, 198, 36, 14, strong: true, wrap: i == 4, right: true));
        }
        BrowserText(parent, "MarketNote", H("trade_depth_help"), 174, 440, 678, 22, 10.5f, WebMuted);
        WebBox(parent, "TradeForm", 868, 0, 252, 464, WebPaper);
        BrowserBox(parent, "FormDivider", 868, 0, 1, 464, WebLine);
        tradeCoinArtwork = CreateCoinArtwork(parent, ServerRoomState.CoinIds[0], 880, 14, 20);
        tradeTitle = BrowserText(parent, "FormTitle", "", 908, 9, 200, 30, 13, strong: true);
        tradeBuy = Widget(parent, "BuyDirection", 880, 46, 110, 28);
        tradeSell = Widget(parent, "SellDirection", 998, 46, 110, 28);
        tradeBuy.Label.fontSize = tradeSell.Label.fontSize = 12.5f;
        BrowserText(parent, "QuantityLabel", Web("trade_quantity"), 880, 79, 228, 18, 11, WebMuted);
        quantity = MakeBrowserQuantity(parent);
        BrowserText(parent, "QuantityStep", Web("quantity_step"), 880, 135, 228, 17, 10.5f, WebMuted);
        tradeAmount = BrowserText(parent, "Estimate", "", 880, 158, 228, 116, 12, wrap: true);
        for (var i = 0; i < 4; i++)
        {
            tradeQuoteLabels.Add(BrowserText(parent, "QuoteLabel" + i, "", 880, 158 + i * 28, 124, 25, 11.5f, WebMuted));
            tradeQuoteValues.Add(BrowserText(parent, "QuoteValue" + i, "", 1006, 158 + i * 28, 102, 25, 12, strong: i == 3, right: true));
        }
        tradeCash = BrowserText(parent, "Cash", "", 880, 275, 228, 44, 11, WebMuted, wrap: true, right: true);
        tradeConfirm = Widget(parent, "ConfirmDirection", 880, 325, 228, 34);
        tradeConfirm.Label.fontSize = 13;
        tradeAll = Widget(parent, "SellAll", 880, 365, 228, 28); tradeAll.Label.fontSize = 11.5f;
        tradeDetails = Widget(parent, "TradeDetails", 880, 399, 110, 27); tradeDetails.Label.fontSize = 11.5f;
        tradeAutoSale = Widget(parent, "AutoSale", 998, 399, 110, 27); tradeAutoSale.Label.fontSize = 11.5f;
        collectionCoin = Widget(parent, "CollectionCoin", 8, 398, 142, 52);
        collectionCoin.Label.enableWordWrapping = true; collectionCoin.Label.fontSize = 11.5f;
        tradingHint = BrowserText(parent, "Hint", "", 880, 430, 228, 32, 10.5f, WebMuted, wrap: true);
    }

    private TMP_InputField MakeBrowserQuantity(Transform parent)
    {
        var input = MakeQuantityField(parent, 880, 98, 228, 36, 16, M3("quantity_hint"));
        input.text = "0.1";
        var changed = BindView(TradeInputChanged);
        input.onValueChanged.AddListener(new UnityAction<string>(_ => changed()));
        return input;
    }

    private TMP_InputField MakeQuantityField(Transform parent, int x, int y, int width, int height, int size, string hint)
    {
        var background = BrowserBox(parent, "Quantity", x, y, width, height, WebBack, true).GetComponent<Image>();
        UiSurfaceAssets.Fill(background);
        WebBorder(background.transform, "InputBorder", 0, 0, width, height);
        var viewport = UiElements.New("TextViewport", background.transform);
        UiElements.Place(viewport, 5, 0, width - 10, height); viewport.AddComponent<RectMask2D>();
        var text = BrowserText(viewport.transform, "Text", "", 0, 0, width - 10, height, size, right: true);
        var placeholder = BrowserText(viewport.transform, "Placeholder", hint, 0, 0, width - 10, height, 12, WebMuted);
        var input = background.gameObject.AddComponent<TMP_InputField>();
        input.targetGraphic = background; input.textViewport = UiElements.Rect(viewport);
        input.textComponent = text; input.placeholder = placeholder; input.fontAsset = font;
        input.pointSize = size; input.lineType = TMP_InputField.LineType.SingleLine;
        input.contentType = TMP_InputField.ContentType.Standard; input.characterLimit = 21;
        input.richText = false; input.restoreOriginalTextOnEscape = false;
        input.navigation = new Navigation { mode = Navigation.Mode.None }; input.transition = Selectable.Transition.ColorTint;
        input.customCaretColor = true; input.caretColor = ServerRoomBrowserTheme.ColorFor(WebInk);
        RegisterBrowserSelectable(input); input.selectionColor = ServerRoomBrowserTheme.Selection;
        return input;
    }

    private void DrawBrowserOperation()
    {
        var parent = operationPage.transform;
        BrowserText(parent, "Title", Web("operation"), 16, 8, 640, 30, 19, WebBlue, strong: true);
        operationCatalog = Widget(parent, "Catalog", 752, 8, 194, 32); CompactWidget(operationCatalog);
        operationSummary = BrowserText(parent, "Summary", "", 16, 43, 930, 26, 12, WebMuted);
        for (var i = 0; i < 2; i++)
        {
            var x = 16 + i * 472;
            var card = BrowserCard(parent, "Upgrade" + i, x, 76, 458, 108);
            var value = BrowserText(card.transform, "Capacity", "", 12, 4, 434, 24, 12.5f, strong: true);
            WebBox(card.transform, "Track", 12, 35, 434, 8, WebSelected, true, radius: 4);
            var fill = WebBox(card.transform, "Load", 12, 35, 1, 8, WebBlue, true, radius: 4).GetComponent<Image>();
            var next = BrowserText(card.transform, "Next", "", 12, 51, 284, 48, 12, WebMuted, wrap: true);
            var buy = Widget(card.transform, "Upgrade", 304, 64, 142, 30); CompactWidget(buy);
            if (i == 0) { powerCapacity = value; powerLoad = fill; powerNext = next; operationPower = buy; }
            else { coolingCapacity = value; coolingLoad = fill; coolingNext = next; operationCooling = buy; }
        }
        operationUpgrade = BrowserText(parent, "Stage", "", 16, 189, 930, 24, 11, WebMuted);
        BrowserCard(parent, "Servers", 16, 218, 930, 154);
        BrowserText(parent, "LeaseTitle", H("ui_server_select"), 28, 218, 906, 24, 10.5f, WebMuted);
        for (var i = 0; i < 5; i++)
        {
            var row = Widget(parent, "LeaseRow" + i, 24, 244 + i * 25, 914, 24);
            CompactWidget(row, 11.5f); row.Label.alignment = TextAlignmentOptions.MidlineLeft; leaseRows.Add(row);
        }
        operationPrevious = Widget(parent, "Previous", 16, 380, 88, 26); operationNext = Widget(parent, "Next", 240, 380, 88, 26);
        operationPager = BrowserText(parent, "Page", "", 112, 380, 120, 26, 11, WebMuted);
        operationLease = BrowserText(parent, "SelectedServer", "", 344, 380, 602, 26, 12, WebBlue, right: true);
        leaseThree = Widget(parent, "LeaseThree", 16, 421, 302, 32); leaseFive = Widget(parent, "LeaseFive", 330, 421, 302, 32);
        leaseSeven = Widget(parent, "LeaseSeven", 644, 421, 302, 32);
        foreach (var button in new[] { leaseThree, leaseFive, leaseSeven, operationPrevious, operationNext }) CompactWidget(button, 12, true);
    }

    private void DrawBrowserRack(Transform parent)
    {
        browserRack = WebBox(parent, "DeviceDetails", 0, 124, 1120, 464, WebBack);
        var root = browserRack.transform;
        BrowserCard(root, "SummaryCard", 16, 10, 1088, 80);
        panelBody = BrowserText(root, "DeviceSummary", "", 28, 15, 850, 69, 16, wrap: true);
        rackState = StatePill(root, "DeviceState", 906, 22, 180);
        actions = UiElements.New("ActivationActions", root); UiElements.Place(actions, 24, 113, 1072, 202);
        primaryAction = Widget(actions.transform, "Primary", 0, 0, 300, 38); CompactWidget(primaryAction);
        StyleWidget(primaryAction, WebBlue, BrowserTone.OnAccent);
        slotStatus = BrowserText(actions.transform, "ActivationStatus", "", 0, 52, 1048, 130, 16, wrap: true);
        slotDiagram = UiElements.New("DeviceTools", root); UiElements.Place(slotDiagram, 24, 101, 1072, 34);
        takeAction = Widget(slotDiagram.transform, "Take", 0, 0, 180, 32);
        rackPower = Widget(slotDiagram.transform, "Power", 190, 0, 100, 32); rackOperate = Widget(slotDiagram.transform, "Manage", 300, 0, 160, 32);
        cpuChoice = Widget(slotDiagram.transform, "CPU", 536, 0, 160, 32); ramChoice = Widget(slotDiagram.transform, "RAM", 708, 0, 160, 32);
        backAction = Widget(root, "BackToPage", 968, 102, 128, 32);
        foreach (var button in new[] { takeAction, rackPower, rackOperate, cpuChoice, ramChoice, backAction }) CompactWidget(button);
        lists = UiElements.New("PartsLists", root); UiElements.Place(lists, 24, 148, 1072, 306);
        BrowserCard(lists.transform, "InstalledCard", 0, 0, 520, 300); BrowserCard(lists.transform, "SourceCard", 548, 0, 524, 300);
        installedHeading = BrowserText(lists.transform, "InstalledHeading", "", 12, 2, 496, 28, 13, strong: true);
        sourceHeading = BrowserText(lists.transform, "SourceHeading", "", 560, 2, 500, 28, 13, strong: true);
        for (var i = 0; i < PageSize; i++)
        {
            var y = 32 + i * 43;
            if (i > 0) { BrowserBox(lists.transform, "InstalledLine" + i, 12, y, 496, 1, WebLine); BrowserBox(lists.transform, "SourceLine" + i, 560, y, 500, 1, WebLine); }
            installedTexts.Add(BrowserText(lists.transform, "Installed" + i, "", 12, y, 394, 42, 12, wrap: true));
            sourceTexts.Add(BrowserText(lists.transform, "Source" + i, "", 560, y, 404, 42, 12, wrap: true));
            installedRows.Add(Widget(lists.transform, "Remove" + i, 416, y + 6, 92, 30));
            sourceRows.Add(Widget(lists.transform, "Install" + i, 972, y + 6, 88, 30));
            CompactWidget(installedRows[i], 12); CompactWidget(sourceRows[i], 12);
        }
        installedPrevious = Widget(lists.transform, "InstalledPrevious", 12, 264, 90, 26); installedNext = Widget(lists.transform, "InstalledNext", 418, 264, 90, 26);
        installedPageLabel = BrowserText(lists.transform, "InstalledPage", "", 110, 264, 300, 26, 11, WebMuted);
        sourcePrevious = Widget(lists.transform, "SourcePrevious", 560, 264, 90, 26); sourceNext = Widget(lists.transform, "SourceNext", 970, 264, 90, 26);
        sourcePageLabel = BrowserText(lists.transform, "SourcePage", "", 658, 264, 304, 26, 11, WebMuted);
        foreach (var button in new[] { installedPrevious, installedNext, sourcePrevious, sourceNext }) CompactWidget(button, 11.5f);
    }

    private void DrawBrowserCatalog(Transform parent)
    {
        browserCatalog = WebBox(parent, "HardwareWebsite", 0, 124, 1120, 464, BrowserTone.CatalogBack);
        var root = browserCatalog.transform;
        catalogCategories.Add(Widget(root, "Machines", 24, 12, 172, 32));
        catalogCategories.Add(Widget(root, "Components", 208, 12, 120, 32));
        catalogCategories.Add(Widget(root, "Equipment", 340, 12, 120, 32));
        catalogCategories.Add(Widget(root, "DirectedT5", 472, 12, 120, 32));
        catalogEmpty = BrowserText(root, "EmptyComponents", "", 48, 100, 640, 120, 16, WebMuted, wrap: true);
        catalogSummary = BrowserText(root, "Summary", "", 600, 12, 496, 32, 11, WebMuted, right: true);
        foreach (var tab in catalogCategories) tab.Label.fontSize = 12.5f;
        for (var i = 0; i < 10; i++)
        {
            var x = 24 + i % 2 * 362; var y = 57 + i / 2 * 70;
            var card = BrowserCard(root, "Product" + i, x, y, 350, 68, edge: BrowserTone.CatalogLine); productCards.Add(card);
            WebBox(card.transform, "ImageGround", 8, 15, 64, 38, BrowserTone.ArtworkGround, true);
            WebBorder(card.transform, "ImageBorder", 8, 15, 64, 38, BrowserTone.CatalogLine);
            var image = UiElements.Image(card.transform, "Artwork", Color.white, false);
            UiElements.Place(image.gameObject, 8, 15, 64, 38); image.preserveAspect = true; productImages.Add(image);
            productNames.Add(BrowserText(card.transform, "Name", "", 82, 4, 175, 24, 12.5f, strong: true));
            productSlots.Add(BrowserText(card.transform, "Slots", "", 82, 28, 175, 16, 10.5f, WebMuted));
            productPrices.Add(BrowserText(card.transform, "BasePrice", "", 82, 46, 175, 18, 10.5f, WebMuted));
            var order = Widget(card.transform, "Reserve", 263, 13, 80, 30); order.Label.fontSize = 11.5f;
            order.Label.enableWordWrapping = true;
            StyleWidget(order, WebBrown, BrowserTone.OnAccent); catalogProducts.Add(order);
            var stored = BrowserText(card.transform, "StoredCount", "", 263, 47, 80, 17, 10.5f, WebMuted, right: true);
            productStoredCounts.Add(stored);
        }
        catalogOrdersHeading = BrowserText(root, "MyOrders", Web("orders"), 764, 57, 332, 24, 13, strong: true);
        for (var i = 0; i < 5; i++)
        {
            var x = 764; var y = 85 + i * 63;
            var face = WebBox(root, "OrderCard" + i, x, y, 332, 58, WebPaper, true);
            UiSurfaceAssets.Fill(face.GetComponent<Image>(),10); reservationFaces.Add(face.GetComponent<Image>());
            var solid = UiElements.New("OrderSolidBorder" + i, root); UiElements.Place(solid, x, y, 332, 58);
            WebBorder(solid.transform, "Border", 0, 0, 332, 58, BrowserTone.CatalogLine); reservationSolidBorders.Add(solid);
            var dashed = UiElements.New("OrderDashedBorder" + i, root); UiElements.Place(dashed, x, y, 332, 58);
            BrowserDashedBorder(dashed.transform, 332, 58); reservationEmptyBorders.Add(dashed);
            reservationNames.Add(BrowserText(root, "OrderName" + i, "", x + 10, y + 3, 312, 27, 11.5f, strong: true, wrap: true));
            var change = Widget(root, "ChangeOrder" + i, x + 205, y + 31, 55, 23); change.Label.fontSize = 11;
            var cancel = Widget(root, "CancelOrder" + i, x + 266, y + 31, 58, 23); cancel.Label.fontSize = 11;
            orderActions.Add(change); cancelActions.Add(cancel);
            reservationDetails.Add(BrowserText(root, "OrderDetails" + i, "", x + 10, y + 31, 189, 23, 10.5f, WebMuted));
            emptyOrders.Add(BrowserText(root, "EmptyOrder" + i, Web("empty_order", i + 1), x + 10, y + 4, 312, 50, 12, WebMuted));
        }
        catalogNote = BrowserText(root, "Terms", "", 24, 414, 1072, 47, 11, BrowserTone.CatalogMuted, wrap: true);
        browserCatalog.SetActive(false);
    }

    private void DrawBrowserConfirmation(Transform parent)
    {
        // Keep title-bar minimize/close and the taskbar reachable while an order
        // is pending. Browser content remains modal under the raycast shield.
        confirmShield = WebBox(parent, "ConfirmationShield", 0, 36, 1120, 570, BrowserTone.Shield, false, true);
        confirmFace = WebBox(confirmShield.transform, "Confirmation", 270, 74, 580, 420, WebPaper, true, true,
            RenderingGeometry.WindowRadius);
        WebLabel(confirmFace.transform, "Title", M3("confirm"), 24, 16, 532, 34, 19);
        confirmText = BrowserText(confirmFace.transform, "Terms", "", 24, 66, 532, 190, 17, wrap: true);
        confirmText.alignment = TextAlignmentOptions.TopLeft;
        confirmPrevious = Widget(confirmFace.transform, "TermsPrevious", 24, 270, 80, 26);
        confirmNext = Widget(confirmFace.transform, "TermsNext", 476, 270, 80, 26);
        confirmPager = BrowserText(confirmFace.transform, "TermsPage", "", 112, 270, 356, 26, 11, WebMuted);
        foreach (var button in new[] { confirmPrevious, confirmNext }) CompactWidget(button, 11);
        confirmDetails = Widget(confirmFace.transform, "Details", 24, 314, 532, 32);
        confirmDetails.Root.SetActive(false);
        confirmCancel = Widget(confirmFace.transform, "Cancel", 262, 358, 128, 38);
        confirmAccept = Widget(confirmFace.transform, "Accept", 404, 358, 152, 38);
        StyleWidget(confirmCancel, WebPaper, WebInk, true); StyleWidget(confirmAccept, WebBlue, BrowserTone.OnAccent);
        confirmShield.SetActive(false);
    }
}
