using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

// A read never entered its lease. This is a normal temporary refusal, not a
// calculation, source-integrity, or rendering failure.
internal sealed class ServerRoomReadUnavailableException : Exception
{
    internal ServerRoomReadUnavailableException(string message) : base(message) { }
}

internal sealed partial class ServerRoomRuntime
{
    private T Read<T>(Func<ServerRoomState.Document, T> evaluate)
    {
        if (executing || operation != null || !OwnerCurrent() || document == null || error != null)
            throw new ServerRoomReadUnavailableException("机房会话尚未就绪。");
        executing = true; operationLease = new object(); T result = default!;
        try
        {
            if (!adapter.TryRun(operationLease, () =>
            {
                var source = document!; RequireSource(source);
                result = evaluate(source);
                adapter.RequireCurrent(bound!); RequireSource(source);
            })) throw new ServerRoomReadUnavailableException("此前资产操作仍未完成。");
        }
        finally { operationLease = null; executing = false; }
        return result;
    }
    internal void RequireToday(ServerRoomState.Document current)
    {
        if (error != null || NightPending || nightError != null || !current.Enabled || !current.Market.Initialized ||
            !adapter.DayAvailable || current.Market.QuoteDay != adapter.Day)
            throw new InvalidOperationException("今日币市尚未就绪，暂停交易。");
    }
    internal ServerRoomEconomy.Forecast Forecast(ServerRoomState.Document current,
        IReadOnlyList<ServerRoomEconomy.MachineFact> machines) => Read(source =>
    {
        if (!ReferenceEquals(source, current)) throw new InvalidOperationException("机房预测来源已变化。");
        return ServerRoomEconomy.ForecastNight(source, machines, adapter.Cash(bound!), Benefits);
    });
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
        { LastFailure = new InvalidOperationException("工作间和储物箱内的电子零件不足。"); return null; }
        return new PreparedChange(ServerRoomEconomy.PrepareMaintenance(source, id), next);
    }, true);
    internal ServerRoomEconomy.LeaseQuote LeaseQuote(string id, int days) => Read(source =>
        ServerRoomEconomy.QuoteLease(source, adapter.Machine(source, id), days, adapter.Day, Benefits, CollectionLeaseSource));
    internal bool Lease(string id, int days) => Run(source => new PreparedChange(ServerRoomEconomy.PrepareLease(source,
        adapter.Machine(source, id), days, adapter.Day, Guid.NewGuid().ToString("N"), Benefits, CollectionLeaseSource)), true);
    internal long MaximumTrade(string coin, bool buy) => Read(source =>
    {
        RequireToday(source);
        return ServerRoomTradeMath.Maximum(source, ServerRoomMarket.CoinIndex(coin), buy, adapter.Cash(bound!), Benefits);
    });
    internal ServerRoomTradeMath.TradeQuote TradeQuote(string coin, long units, bool buy) => Read(source =>
    {
        RequireToday(source);
        return ServerRoomTradeMath.Preview(source, ServerRoomMarket.CoinIndex(coin), units, buy, Benefits, adapter.PresentationRevision);
    });
    internal bool TradeConfirmed(string coin, long units, bool buy, int expectedDay, decimal expectedPrice,
        long expectedRevision, long expectedNet, long expectedCollectionRevision,
        CollectionBenefits.Snapshot expectedBenefits, decimal expectedFeeRate) => Run(source =>
    {
        RequireToday(source);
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
