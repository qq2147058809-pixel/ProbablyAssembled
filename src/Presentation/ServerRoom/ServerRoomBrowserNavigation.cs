using System;
using System.Collections.Generic;

namespace PCExpansion;

/// <summary>浏览器仅保存导航位置；历史项不保存或重放资产命令。</summary>
internal sealed class ServerRoomBrowserNavigation
{
    internal enum Page { Overview, Mining, Trading, Operation, Catalog, Rack, Forecast, Machine, Network, AutoSale, Ledger, Guide, TradeDetails, HardwarePerformance, Materials, Dies, Blueprints }
    internal readonly struct Route : IEquatable<Route>
    {
        internal Page Kind { get; }
        internal int Parameter { get; }
        internal Route(Page kind, int parameter = 0) { Kind = kind; Parameter = parameter; }
        internal int Site => Kind switch {
            Page.Trading or Page.TradeDetails => 1, Page.Catalog => 2, Page.Blueprints => 5,
            Page.Materials => 3, Page.Dies => 4, _ => 0
        };
        public bool Equals(Route other) => Kind == other.Kind && Parameter == other.Parameter;
        public override bool Equals(object? other) => other is Route route && Equals(route);
        public override int GetHashCode() => ((int)Kind * 397) ^ Parameter;
        public static bool operator ==(Route left, Route right) => left.Equals(right);
        public static bool operator !=(Route left, Route right) => !left.Equals(right);
    }

    private const int Limit = 32;
    internal const int SiteCount = 6;
    private readonly List<Route>[] history = { new(), new(), new(), new(), new(), new() };
    internal readonly List<int> OpenedSites = new();
    private readonly int[] positions = new int[SiteCount];
    internal int Site { get; private set; }
    internal Route Current => history[Site][positions[Site]];
    internal bool CanGoBack => positions[Site] > 0;
    internal bool CanGoForward => positions[Site] + 1 < history[Site].Count;

    internal ServerRoomBrowserNavigation() => Reset();

    internal void Reset()
    {
        for (var site = 0; site < SiteCount; site++) { history[site].Clear(); positions[site] = 0; }
        history[0].Add(new Route(Page.Overview));
        history[1].Add(new Route(Page.Trading));
        history[2].Add(new Route(Page.Catalog));
        history[3].Add(new Route(Page.Materials));
        history[4].Add(new Route(Page.Dies));
        history[5].Add(new Route(Page.Blueprints));
        OpenedSites.Clear();
        Site = 0;
    }

    internal Route SelectSite(int site)
    {
        if (site < 0 || site >= history.Length) throw new ArgumentOutOfRangeException(nameof(site));
        if (!OpenedSites.Contains(site)) OpenedSites.Add(site);
        Site = site;
        return Current;
    }

    internal Route Navigate(Route route)
    {
        if (!Enum.IsDefined(typeof(Page), route.Kind) ||
            route.Kind is Page.Rack or Page.Machine && (route.Parameter < 0 || route.Parameter >= 10) ||
            route.Kind is Page.Trading or Page.TradeDetails or Page.Network && (route.Parameter < 0 || route.Parameter >= 5) ||
            route.Kind == Page.Guide && (route.Parameter < 0 || route.Parameter >= 3) ||
            route.Kind == Page.Catalog && (route.Parameter < 0 || route.Parameter >= 4))
            throw new ArgumentOutOfRangeException(nameof(route));
        SelectSite(route.Site);
        if (route == Current) return Current;
        var list = history[Site];
        if (CanGoForward) list.RemoveRange(positions[Site] + 1, list.Count - positions[Site] - 1);
        list.Add(route);
        if (list.Count > Limit) list.RemoveAt(0);
        positions[Site] = list.Count - 1;
        return Current;
    }

    internal Route Back()
    {
        if (CanGoBack) positions[Site]--;
        return Current;
    }

    internal Route Forward()
    {
        if (CanGoForward) positions[Site]++;
        return Current;
    }
}
