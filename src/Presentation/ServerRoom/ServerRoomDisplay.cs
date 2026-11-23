using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;

namespace PCExpansion;

internal static class ServerRoomDisplay
{
    internal static string PriceNumber(decimal value) => value != 0m && Math.Abs(value) < .01m
        ? value.ToString("0.###E+0", CultureInfo.InvariantCulture)
        : decimal.Round(value, 2, MidpointRounding.AwayFromZero)
            .ToString(Math.Abs(value) > 1000000000m ? "0.##E+0" : "0.##", CultureInfo.InvariantCulture);
    internal static string AveragePrice(decimal cost, long microUnits)
    {
        if (microUnits == 0) return "0";
        var units = microUnits / 1000000m;
        return Math.Abs(cost) > 1000000000m * Math.Abs(units)
            ? ((double)cost / (microUnits / 1000000d)).ToString("0.##E+0", CultureInfo.InvariantCulture)
            : PriceNumber(cost / units);
    }
    internal static string Quantity(long units) => (units / 1000000m).ToString("0.######", CultureInfo.InvariantCulture);

    internal enum RackState { Locked, Empty, Running, Stopped, Leased }
    internal static RackState RackStatus(bool locked, bool occupied, bool leased, bool powered, bool capable, bool planned)
        => locked ? RackState.Locked : !occupied ? RackState.Empty : leased ? RackState.Leased :
            powered && capable && planned ? RackState.Running : RackState.Stopped;
    internal static decimal ChangePercent(decimal current, decimal previous) => (current / previous - 1m) * 100m;
    // Preserve the headline's original decimal operation order separately from the list's ratio.
    internal static decimal DifferencePercent(decimal current, decimal previous) => (current - previous) / previous * 100m;
    internal static decimal Slippage(decimal value, decimal quantity, decimal price) => (value / quantity / price - 1m) * 100m;
    internal static decimal ReferenceNet(IReadOnlyList<decimal> prices, IReadOnlyList<decimal> produced, decimal payable) =>
        Enumerable.Range(0, 5).Sum(index => prices[index] * produced[index]) - payable;

    internal sealed class Wallet
    {
        internal string Id { get; }
        internal long MicroUnits { get; }
        internal long BoughtMicro { get; }
        internal long MinedMicro { get; }
        internal decimal Cost { get; }
        internal decimal Price { get; }
        internal decimal Quantity => MicroUnits / 1000000m;
        internal decimal MarketValue => Quantity * Price;
        internal Wallet(string id, long units, long bought, long mined, decimal cost, decimal price)
        { Id = id; MicroUnits = units; BoughtMicro = bought; MinedMicro = mined; Cost = cost; Price = price; }
    }
    internal sealed class Rack
    {
        internal int Index { get; }
        internal string RecordId { get; }
        internal string Kind { get; }
        internal bool PoweredOn { get; }
        internal string CoinId { get; }
        internal int Priority { get; }
        internal int Mode { get; }
        internal decimal Health { get; }
        internal string StateKey => Kind == "server" ? "server_idle" : PoweredOn ? "powered_on" : "powered_off";
        internal Rack(int index, string id, string kind, bool powered, string coin, int priority, int mode, decimal health)
        { Index = index; RecordId = id; Kind = kind; PoweredOn = powered; CoinId = coin; Priority = priority; Mode = mode; Health = health; }
    }
    internal sealed class Snapshot
    {
        internal bool Ready { get; }
        internal string? Error { get; }
        internal long Revision { get; }
        internal bool Enabled { get; }
        internal bool NightPending { get; }
        internal int HighestTier { get; }
        internal int UnlockedSlots { get; }
        internal int? Day { get; }
        internal IReadOnlyList<Wallet> Wallets { get; }
        internal IReadOnlyList<Rack> Racks { get; }
        internal decimal MarketValue => Wallets.Sum(wallet => wallet.MarketValue);
        internal Snapshot(bool ready, string? error, long revision, bool enabled, bool nightPending,
            int highestTier, int slots, int? day, IEnumerable<Wallet> wallets, IEnumerable<Rack> racks)
        { Ready = ready; Error = error; Revision = revision; Enabled = enabled; NightPending = nightPending;
          HighestTier = highestTier; UnlockedSlots = slots; Day = day;
          Wallets = Array.AsReadOnly(wallets.ToArray()); Racks = Array.AsReadOnly(racks.OrderBy(rack => rack.Index).ToArray()); }
    }
    internal static Snapshot Empty(string? error = null) => new(false, error, -1, false, false,
        0, 0, null, Array.Empty<Wallet>(), Array.Empty<Rack>());
}
