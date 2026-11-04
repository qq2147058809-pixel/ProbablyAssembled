#nullable disable
using System;
using System.Linq;
using static PCExpansion.ServerRoomDisplay;
using System.Collections.Generic;

using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UiEventTrigger = UnityEngine.EventSystems.EventTrigger;
using UnityEngine.UI;
using BrowserTone = PCExpansion.ServerRoomBrowserPalette.Tone;

namespace PCExpansion;

internal sealed partial class ServerRoomView
{
    private sealed class ChartMarkerVisual
    {
        internal GameObject Root;
        internal Image Shape;
        internal TextMeshProUGUI Label;
        internal ServerRoomChartModel.Marker Marker;
    }
    private readonly List<ChartMarkerVisual> chartMarkers = new();
    private GameObject chartMarkerTip;
    private TextMeshProUGUI chartMarkerTipText;

    private void DrawChartMarkers()
    {
        // At most two aggregate markers per daily quote. Pointer callbacks reuse this fixed pool.
        for (var i = 0; i < 60; i++)
        {
            var visual = new ChartMarkerVisual();
            visual.Root = Box(chart.transform, "DailyTrade" + i, 0, 0, 16, 16, Color.clear, true);
            var shape = BrowserBox(visual.Root.transform, "Shape", 2, 2, 12, 12, BrowserTone.ChartBuy);
            visual.Shape = shape.GetComponent<Image>();
            visual.Label = BrowserText(visual.Root.transform, "Side", "", 0, 0, 16, 16, 9, BrowserTone.ChartMarkerInk);
            visual.Label.alignment = TextAlignmentOptions.Center;
            visual.Label.raycastTarget = false;
            var trigger = visual.Root.AddComponent<UiEventTrigger>();
            trigger.triggers = new System.Collections.Generic.List<UiEventTrigger.Entry>();
            void On(EventTriggerType type, Action action)
            {
                var entry = new UiEventTrigger.Entry { eventID = type, callback = new UiEventTrigger.TriggerEvent() };
                var callback = BindView(action);
                entry.callback.AddListener(new UnityAction<BaseEventData>(_ => callback()));
                trigger.triggers.Add(entry);
            }
            On(EventTriggerType.PointerEnter, () => ShowChartMarkerTip(visual));
            On(EventTriggerType.PointerExit, HideChartMarkerTip);
            visual.Root.SetActive(false); chartMarkers.Add(visual);
        }
        chartMarkerTip = WebBox(chart.transform, "DailyTradeTip", 0, 0, ServerRoomChartModel.TipWidth, ServerRoomChartModel.TipHeight, WebPaper, true);
        // The tooltip never takes pointer ownership from another nearby marker.
        chartMarkerTip.GetComponent<Image>().raycastTarget = false;
        WebBorder(chartMarkerTip.transform, "Border", 0, 0, ServerRoomChartModel.TipWidth, ServerRoomChartModel.TipHeight);
        chartMarkerTipText = BrowserText(chartMarkerTip.transform, "Text", "", 9, 5, ServerRoomChartModel.TipWidth - 18, ServerRoomChartModel.TipHeight - 10, 12, WebInk, wrap: true);
        chartMarkerTipText.raycastTarget = false;
        chartMarkerTip.SetActive(false);
    }
    private void HideChartMarkerTip()
    { if (UiElements.Alive(chartMarkerTip)) chartMarkerTip.SetActive(false); }
    private void ShowChartMarkerTip(ChartMarkerVisual visual)
    {
        if (confirmation != null || browserMinimized || !visual.Root.activeInHierarchy) return;
        var marker = visual.Marker;
        chartMarkerTipText.text = Web("chart_daily_trade", marker.Point.Day,
            Web(marker.Buy ? "chart_buy" : "chart_sell"),
            (marker.MicroUnits / 1000000m).ToString("0.######", System.Globalization.CultureInfo.InvariantCulture), PriceNumber(marker.Point.Price));
        // Chart-local bounds are 678 x 263. Put the compact tip across from its anchor.
        var position = ServerRoomChartModel.TipPosition(marker.Point);
        UiElements.Place(chartMarkerTip, position.X, position.Y, ServerRoomChartModel.TipWidth, ServerRoomChartModel.TipHeight);
        chartMarkerTip.transform.SetAsLastSibling(); chartMarkerTip.SetActive(true);
    }
    private void RefreshChartMarkers(ServerRoomState.Document current)
    {
        HideChartMarkerTip();
        foreach (var visual in chartMarkers) visual.Root.SetActive(false);
        if (!current.Market.Initialized) return;
        var points = ServerRoomChartModel.Points(current.Market.History.Select(day =>
            new ServerRoomChartModel.DayPrice(day.Day, day.Prices[selectedCoin])).ToArray());
        var markers = ServerRoomChartModel.Markers(points, current.Ledger.Days.Select(day =>
            new ServerRoomChartModel.DayTrade(day.Date, day.Amount.BoughtMicro[selectedCoin],
                day.Amount.SoldBoughtMicro[selectedCoin] + day.Amount.SoldMinedMicro[selectedCoin])).ToArray());
        for (var i = 0; i < markers.Count; i++)
        {
            var marker = markers[i]; var visual = chartMarkers[i]; visual.Marker = marker;
            // Separate both sides on the same date, including the first and last quote.
            var position = ServerRoomChartModel.MarkerPosition(marker);
            UiElements.Place(visual.Root, position.X, position.Y, 16, 16);
            SetBrowserTone(visual.Shape, marker.Buy ? BrowserTone.ChartBuy : BrowserTone.ChartSell);
            UiElements.Rect(visual.Shape.gameObject).localEulerAngles = marker.Buy ? Vector3.zero : new Vector3(0, 0, 45);
            visual.Label.text = Web(marker.Buy ? "chart_buy_short" : "chart_sell_short");
            visual.Root.SetActive(true);
        }
    }
    private void ReleaseChartReferences()
    { chartMarkers.Clear(); chartMarkerTip = null; chartMarkerTipText = null; }
}
