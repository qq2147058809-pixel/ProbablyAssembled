using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

/// <summary>Read-only daily chart projection. Ledger amounts are never presented as individual fills.</summary>
internal static class ServerRoomChartModel
{
    internal readonly struct Point
    {
        internal readonly int Day;
        internal readonly decimal Price;
        internal readonly float X;
        internal readonly float Y;
        internal readonly int Direction;
        internal Point(int day, decimal price, float x, float y, int direction) { Day = day; Price = price; X = x; Y = y; Direction = direction; }
    }
    internal readonly struct Marker
    {
        internal readonly Point Point;
        internal readonly bool Buy;
        internal readonly decimal MicroUnits;
        internal Marker(Point point, bool buy, decimal microUnits) { Point = point; Buy = buy; MicroUnits = microUnits; }
    }
    internal readonly struct Position
    {
        internal readonly float X;
        internal readonly float Y;
        internal Position(float x, float y) { X = x; Y = y; }
    }
    internal readonly struct DayPrice
    {
        internal readonly int Day;
        internal readonly decimal Price;
        internal DayPrice(int day, decimal price) { Day = day; Price = price; }
    }
    internal readonly struct DayTrade
    {
        internal readonly int Day;
        internal readonly decimal BoughtMicro;
        internal readonly decimal SoldMicro;
        internal DayTrade(int day, decimal boughtMicro, decimal soldMicro) { Day = day; BoughtMicro = boughtMicro; SoldMicro = soldMicro; }
    }
    internal const int TipWidth = 240, TipHeight = 84;
    internal static Position MarkerPosition(Marker marker) => new(
        Math.Clamp(marker.Point.X + (marker.Buy ? -6 : 6), 82, 624) - 8,
        Math.Clamp(marker.Point.Y + (marker.Buy ? -12 : 12), 26, 200) - 8);
    internal static Position TipPosition(Point point) => new(
        Math.Clamp(point.X - TipWidth / 2f, 4, 678 - TipWidth - 4),
        Math.Clamp(point.Y < 113 ? point.Y + 25 : point.Y - TipHeight - 25, 4, 263 - TipHeight - 4));
    internal static long CalendarDays(int firstDay, int lastDay) => (long)lastDay - firstDay + 1;
    internal static List<Point> Points(IReadOnlyList<DayPrice> history)
    {
        var result = new List<Point>();
        if (history.Count == 0) return result;
        var prices = history.Select(day => day.Price).ToArray();
        var low = prices.Min(); var high = prices.Max(); var span = high - low;
        var elapsedDays = CalendarDays(history[0].Day, history[^1].Day) - 1;
        for (var i = 0; i < prices.Length; i++)
            result.Add(new Point(history[i].Day, prices[i],
                elapsedDays == 0 ? 624 : 82 + (history[i].Day - history[0].Day) * 542f / elapsedDays,
                span == 0 ? 113 : 38 + (float)((high - prices[i]) / span) * 150,
                i == 0 ? 0 : prices[i].CompareTo(prices[i - 1])));
        return result;
    }
    internal static List<Marker> Markers(IReadOnlyList<Point> points, IReadOnlyList<DayTrade> trades)
    {
        var result = new List<Marker>();
        foreach (var point in points)
        {
            var index = -1;
            for (var i = 0; i < trades.Count; i++) if (trades[i].Day == point.Day) { index = i; break; }
            if (index < 0) continue;
            var day = trades[index];
            if (day.BoughtMicro > 0) result.Add(new Marker(point, true, day.BoughtMicro));
            var sold = day.SoldMicro;
            if (sold > 0) result.Add(new Marker(point, false, sold));
        }
        return result;
    }
}
