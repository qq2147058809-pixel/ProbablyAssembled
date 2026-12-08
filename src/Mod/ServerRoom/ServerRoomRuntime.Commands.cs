using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

internal sealed partial class ServerRoomRuntime
{
    internal bool CanRead => adapter.Enabled && ReadReady;
    private bool ReadReady => !executing && operation == null && OwnerCurrent() && document != null && error == null;
    private bool TryRead<T>(Func<ServerRoomState.Document, T> evaluate, out T value)
    {
        value = default!;
        if (!ReadReady || !adapter.Enabled && !RecoveringOriginal) return false;
        executing = true; operationLease = new object(); T result = default!;
        try
        {
            if (!adapter.TryRun(operationLease, () =>
            {
                var source = document!; RequireSource(source);
                result = evaluate(source);
                RequireSource(source);
            })) return false;
        }
        finally { operationLease = null; executing = false; }
        value = result; return true;
    }
    internal bool CanTradeToday(ServerRoomState.Document current) => adapter.Enabled && ReferenceEquals(current, document) &&
        error == null && !NightPending && nightError == null && current.Enabled && current.Market.Initialized &&
        adapter.DayAvailable && current.Market.QuoteDay == adapter.Day;
    internal bool TryForecast(ServerRoomState.Document current, IReadOnlyList<ServerRoomEconomy.MachineFact> machines,
        out ServerRoomEconomy.Forecast result)
    {
        result = null!;
        return adapter.Enabled && TryRead(source =>
        {
            if (!ReferenceEquals(source, current)) throw new InvalidOperationException("机房预测来源已变化。");
            return ServerRoomEconomy.ForecastNight(source, machines, adapter.Cash(bound!), Benefits);
        }, out result);
    }
    internal bool Enable() => Run(source => source.Enabled ? null :
        new PreparedChange(ServerRoomState.PrepareEnable(source)), true);
    internal bool Upgrade(bool power) => Run(source =>
    {
        var stage = ServerRoomState.CompletedStages(source);
        if (!source.Enabled || stage == 5 || (power ? source.Upgrades[stage].Power : source.Upgrades[stage].Cooling)) return null;
        return new PreparedChange(ServerRoomState.PrepareUpgrade(source, power));
    }, true);
    internal bool Power(string id, bool on) => Run(source =>
    {
        var fact = adapter.Machine(source, id);
        if (on && (fact.Kind != "mining" || !fact.CanRun))
        { LastFailure = new InvalidOperationException("矿机配件不完整或损坏，不能开机。"); return null; }
        return new PreparedChange(ServerRoomEconomy.PreparePower(source, id, on));
    }, true);
    internal bool MineCoin(string id, string coin) => Run(source => new PreparedChange(ServerRoomEconomy.PrepareCoin(source, id, coin)), true);
    internal bool MineAll(string coin) => Run(source => new PreparedChange(ServerRoomEconomy.PrepareAllCoins(source, coin)), true);
    internal bool Priority(string id, int priority) => Run(source => new PreparedChange(ServerRoomEconomy.PreparePriority(source, id, priority)), true);
    internal bool Mode(string id, int mode, bool downshift) => Run(source => new PreparedChange(ServerRoomEconomy.PrepareMode(source, id, mode, downshift)), true);
    internal bool Pool(string coin, int pool) => Run(source => new PreparedChange(ServerRoomEconomy.PreparePool(source, coin, pool)), true);
    internal bool AutoSale(ServerRoomState.AutoSalePolicy policy) => Run(source => new PreparedChange(ServerRoomEconomy.PreparePolicy(source, policy)), true);
    internal bool Maintain(string id) => Run(source =>
    {
        var fact = adapter.Machine(source, id);
        var next = adapter.Storage.Items.ToList();
        if (!WorkroomComponentParts.ConsumeMaterial(next, "common_electronic", ServerRoomEconomy.MaintenanceMaterials(fact.Tier)))
        { LastFailure = new InvalidOperationException(LanguageText.Get("serverroom.maintenance.missing_electronics")); return null; }
        return new PreparedChange(ServerRoomEconomy.PrepareMaintenance(source, id), next);
    }, true);
    internal bool TryLeaseQuote(string id, int days, out ServerRoomEconomy.LeaseQuote? quote, out string refusal)
    {
        quote = null; refusal = "";
        if (!adapter.Enabled) return false;
        var reason = "";
        var available = TryRead<ServerRoomEconomy.LeaseQuote?>(source =>
        {
            var machine = adapter.Machine(source, id); var benefits = Benefits;
            reason = ServerRoomEconomy.LeaseRefusal(source, machine, days, adapter.Day, benefits);
            return reason.Length != 0 ? null : ServerRoomEconomy.QuoteLease(source, machine, days, adapter.Day, benefits, CollectionLeaseSource);
        }, out quote);
        refusal = reason; return available;
    }
    internal bool Lease(string id, int days) => Run(source =>
    {
        var machine = adapter.Machine(source, id); var benefits = Benefits;
        var refusal = ServerRoomEconomy.LeaseRefusal(source, machine, days, adapter.Day, benefits);
        if (refusal.Length != 0) { LastFailure = new InvalidOperationException(refusal); return null; }
        return new PreparedChange(ServerRoomEconomy.PrepareLease(source, machine, days, adapter.Day,
            Guid.NewGuid().ToString("N"), benefits, CollectionLeaseSource));
    }, true);
    internal bool TryMaximumTrade(string coin, bool buy, out long quantity)
    {
        quantity = 0;
        return document != null && CanTradeToday(document) && TryRead(source =>
            ServerRoomTradeMath.Maximum(source, ServerRoomMarket.CoinIndex(coin), buy, adapter.Cash(bound!), Benefits), out quantity);
    }
    internal bool TryTradeQuote(string coin, long units, bool buy, out ServerRoomTradeMath.TradeQuote quote)
    {
        quote = null!;
        return document != null && CanTradeToday(document) && TryRead(source =>
        {
            var index = ServerRoomMarket.CoinIndex(coin);
            var benefits = Benefits;
            var estimate = ServerRoomTradeProtocol.Estimate(source.Market.Prices[index], ServerRoomTradeMath.Depth(index),
                units, buy, source.Coins[index].DailyNetMicro, ServerRoomTradeMath.FeeRate(benefits));
            return new ServerRoomTradeMath.TradeQuote(source, index, units, buy, estimate, benefits, adapter.PresentationRevision);
        }, out quote);
    }
    internal bool TradeConfirmed(string coin, long units, bool buy, int expectedDay, decimal expectedPrice,
        long expectedRevision, long expectedNet, long expectedCollectionRevision,
        CollectionBenefits.Snapshot expectedBenefits, decimal expectedFeeRate) => Run(source =>
    {
        if (!CanTradeToday(source)) { LastOutcome = ServerRoomOutcome.Refused; return null; }
        var index = ServerRoomMarket.CoinIndex(coin); var benefits = Benefits;
        if (source.Market.QuoteDay != expectedDay || source.Market.Prices[index] != expectedPrice ||
            source.Revision != expectedRevision || source.Coins[index].DailyNetMicro != expectedNet ||
            adapter.PresentationRevision != expectedCollectionRevision || !benefits.Equals(expectedBenefits) ||
            ServerRoomTradeMath.FeeRate(benefits) != expectedFeeRate)
        { LastOutcome = ServerRoomOutcome.Stale; return null; }
        return new PreparedChange(ServerRoomTradeMath.Prepare(source, coin, units, buy,
            adapter.Cash(bound!), expectedDay, benefits));
    }, true);
}
