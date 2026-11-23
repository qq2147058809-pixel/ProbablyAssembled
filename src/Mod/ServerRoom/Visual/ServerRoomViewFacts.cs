using System;
using System.Collections.Generic;
using System.Linq;

namespace PCExpansion;

// One repaint owns one set of machine facts and its forecast. This is not a
// cross-frame cache and never becomes a second business-state owner.
internal sealed class ServerRoomViewFacts
{
    internal ServerRoomState.Document Document { get; }
    private readonly ServerRoomRuntime runtime;
    private IReadOnlyList<ServerRoomEconomy.MachineFact>? machines;
    private IReadOnlyDictionary<string, ServerRoomEconomy.MachineFact>? byId;
    private ServerRoomEconomy.Forecast? forecast;
    internal IReadOnlyList<ServerRoomEconomy.MachineFact> Machines => machines ??= runtime.MachineFacts(Document);
    internal IReadOnlyDictionary<string, ServerRoomEconomy.MachineFact> ById =>
        byId ??= Machines.ToDictionary(machine => machine.RecordId, StringComparer.Ordinal);
    internal ServerRoomEconomy.Forecast? Forecast => forecast ??=
        runtime.TryForecast(Document, Machines, out var value) ? value : null;
    internal ServerRoomViewFacts(ServerRoomRuntime runtime, ServerRoomState.Document document)
    {
        Document = document; this.runtime = runtime;
    }
    internal static ServerRoomReportDisplay.Amounts Map(ServerRoomLedger.Amounts value) => new(
        investmentCash: value.InvestmentCash,
        maintenanceCash: value.MaintenanceCash,
        maintenanceMaterials: value.MaintenanceMaterials,
        electricityCash: value.ElectricityCash,
        buyCash: value.BuyCash,
        miningSaleCash: value.MiningSaleCash,
        tradingSaleCash: value.TradingSaleCash,
        tradingRealized: value.TradingRealized,
        leaseAdvanceCash: value.LeaseAdvanceCash,
        rentEarned: value.RentEarned,
        leaseFeesEarned: value.LeaseFeesEarned,
        leaseRoundingEarned: value.LeaseRoundingEarned,
        tradingFees: value.TradingFees,
        producedCoins: value.ProducedCoins,
        poolFees: value.PoolFees,
        boughtMicro: value.BoughtMicro,
        soldBoughtMicro: value.SoldBoughtMicro,
        soldMinedMicro: value.SoldMinedMicro);
}
